using System.Collections.Concurrent;
namespace Drive.Cloud;

// A durable outbox per NAS. The local file is the payload. Persist the intended
// hash before PUT so a lost response or a crash cannot authorize a blind retry.
internal sealed class ExplorerSync:IDisposable
{
    internal sealed record Entry(long Id,long Bytes,long Stamp,string? Hash,string? Tag,
        string? Attempt=null,string? Alternate=null,string? Conflict=null,bool NeedsMark=false,long RemoteTime=0);
    internal sealed record Ledger(bool Enabled,Dictionary<string,Entry> Files);
    readonly Account account;
    readonly string root,journal;
    readonly Func<string,string> resolve;
    readonly Action changed;
    readonly SyncDav dav;
    readonly CloudRoot provider;
    readonly object gate=new();
    Ledger book;
    readonly Dictionary<string,(Cf.Local Info,long Since)> settling=new();
    readonly ConcurrentDictionary<string,byte> touched=new();
    readonly FileSystemWatcher watcher;
    readonly CancellationTokenSource end=new();
    readonly SemaphoreSlim wake=new(0,1);
    readonly Task loop;
    volatile string status="변경 사항 확인 중…";
    readonly bool testMode;
    volatile bool sending;
    volatile bool stopped;
    int rescan=1;
    internal string Status=>status;
    internal bool Sending=>sending;
    internal static string Journal(Account a)=>Path.Combine(CloudStore.Base,"sync-"+a.Id.ToString("N")+".dpapi");
    static Ledger Load(Account a,string path)
    {
        if(!File.Exists(path))return new(false,new());
        var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),a.Key,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<Ledger>(raw)??throw new InvalidDataException();}
        finally{CryptographicOperations.ZeroMemory(raw);}
    }
    internal static bool Enabled(Account a)=>Load(a,Journal(a)).Enabled;
    internal static void Forget(Account a){File.Delete(Journal(a));File.Delete(Journal(a)+".tmp");}
    void Commit()
    {
        var raw=JsonSerializer.SerializeToUtf8Bytes(book);
        try
        {
            var bytes=ProtectedData.Protect(raw,account.Key,DataProtectionScope.CurrentUser);
            using(var f=File.Create(journal+".tmp")){f.Write(bytes);f.Flush(true);}
            File.Move(journal+".tmp",journal,true);
        }
        finally{CryptographicOperations.ZeroMemory(raw);}
    }
    Entry? Get(string key){lock(gate)return book.Files.GetValueOrDefault(key);}
    void Set(string key,Entry value)
    {
        lock(gate)
        {
            if(stopped)throw new OperationCanceledException();
            var before=Get(key);
            book.Files[key]=value;
            try{Commit();}
            catch{if(before==null)book.Files.Remove(key);else book.Files[key]=before;throw;}
        }
    }
    internal ExplorerSync(Account a,string root,CloudRoot provider,Func<string,string> resolve,
        Action changed,string? testJournal=null,HttpMessageHandler? test=null)
    {
        this.account=a;this.root=root;this.provider=provider;this.resolve=resolve;this.changed=changed;
        testMode=testJournal!=null;
        this.journal=testJournal??Journal(a);
        book=Load(a,journal) with{Enabled=true};
        dav=new SyncDav(a,test);
        watcher=new FileSystemWatcher(root){IncludeSubdirectories=true,InternalBufferSize=32768,
            NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.FileName|NotifyFilters.DirectoryName};
        watcher.Created+=Touch;watcher.Changed+=Touch;watcher.Renamed+=Touch;watcher.Deleted+=Touch;
        watcher.Error+=(_,_)=>Retry();
        try
        {
            watcher.EnableRaisingEvents=true;
            Commit();
            provider.Writable=true;
            provider.BeforeRead=RememberVersion;
            loop=Task.Run(Run);
        }
        catch{watcher.Dispose();dav.Dispose();throw;}
    }
    void Touch(object sender,FileSystemEventArgs e)
    {
        if(stopped)return;
        if(touched.Count<8192)touched[e.FullPath]=0;
        else Interlocked.Exchange(ref rescan,1);
        Signal();
    }
    void Signal(){try{wake.Release();}catch(SemaphoreFullException){}}
    internal void Retry(){Interlocked.Exchange(ref rescan,1);Signal();}
    void Report(string text)
    {
        if(status==text||stopped)return;
        status=text;
        if(testMode)SyncTests.Note(text);
        try{changed();}catch{}
    }
    // A version must predate editing. Never take an ETag first seen at save time
    // as permission to replace a previous version.
    readonly ConcurrentDictionary<string,byte> visited=new();
    async Task RememberVersion(Node item,CancellationToken token)
    {
        if(stopped||item.Time==0||Get(item.Relative)!=null||!visited.TryAdd(item.Relative,0))return;
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(end.Token,token);
            timeout.CancelAfter(3500);
            var v=await dav.Head(item.Relative,timeout.Token);
            if(v?.Tag==null||v.Size!=item.Size||v.Time!=item.Time)return;
            lock(gate)if(!stopped&&Get(item.Relative)==null)Set(item.Relative,new(0,-1,0,null,v.Tag));
        }
        catch(Exception){ /* Offline reads stay available. Unverified changes will be kept separately. */ }
        finally{visited.TryRemove(item.Relative,out _);}
    }
    internal static bool Ignored(string name)=>!Node.Valid(name)||name.StartsWith('~')||name.StartsWith('.')||
        name.Equals("Thumbs.db",StringComparison.OrdinalIgnoreCase)||
        new[]{".tmp",".temp",".crdownload",".partial",".part",".download"}.Any(s=>name.EndsWith(s,StringComparison.OrdinalIgnoreCase));
    static string OtherName(string rel)
    {
        var ext=Path.GetExtension(rel);
        var stem=Path.GetFileNameWithoutExtension(rel);
        if(ext.Length>40)ext="";
        if(stem.Length>170)stem=stem[..(char.IsHighSurrogate(stem[169])?169:170)];
        return rel[..(rel.LastIndexOf('/')+1)]+stem+" (PC "+Guid.NewGuid().ToString("N")[..12]+")"+ext;
    }
    IEnumerable<string> Resident(CancellationToken token)
    {
        var dirs=new Stack<string>(account.Folders.Select(f=>Path.Combine(root,f)));
        while(dirs.TryPop(out string? dir))
        {
            token.ThrowIfCancellationRequested();
            string rel=resolve(dir);
            var d=Cf.Inspect(dir,rel,account.Key,true);
            if(d==null||d.Online)continue;
            foreach(var fi in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if(Ignored(fi.Name)||(fi.Attributes&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                if(fi is DirectoryInfo)
                {
                    if(fi.LinkTarget==null&&Cf.MatchesDirectory(fi.FullName,Node.Child(rel,fi.Name),account.Key))dirs.Push(fi.FullName);
                }
                else yield return fi.FullName;
            }
        }
    }
    async Task Run()
    {
        var token=end.Token;
        long nextScan=0,nextRetry=0;
        int failures=0;
        var pending=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? lastError=null;
        try
        {
            while(!token.IsCancellationRequested)
            {
                try
                {
                    bool scan=Interlocked.Exchange(ref rescan,0)!=0;
                    if(scan)nextRetry=0;
                    if(scan||Environment.TickCount64>=nextScan)
                    {
                        nextScan=Environment.TickCount64+120000;
                        foreach(var path in Resident(token))pending.Add(path);
                    }
                    foreach(var path in touched.Keys)
                        if(touched.TryRemove(path,out _)&&File.Exists(path))pending.Add(path);
                    if(Environment.TickCount64>=nextRetry)
                    {
                        int errors=0;
                        foreach(var path in pending.ToArray())
                        {
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                if(await TryFile(path,token)){pending.Remove(path);settling.Remove(path);}
                            }
                            catch(Exception e) when(!token.IsCancellationRequested)
                            {
                                errors++;
                                if(testMode)SyncTests.Note("test file: "+e.GetType().Name+" "+e.Message);
                                lastError=e switch{
                                    HttpRequestException {StatusCode:{} code}=>"HTTP "+(int)code,
                                    HttpRequestException or OperationCanceledException=>"네트워크 대기",
                                    CloudError ce=>ce.Message,
                                    _=>"파일 사용 중 또는 경로 확인 필요"};
                                if(e is HttpRequestException or OperationCanceledException)break;
                            }
                            finally{sending=false;}
                        }
                        failures=errors==0?0:Math.Min(failures+1,6);
                        nextRetry=errors==0?0:Environment.TickCount64+Math.Min(60000,1000<<failures);
                    }
                    string? conflict;
                    lock(gate)conflict=book.Files.Values.LastOrDefault(x=>x.Conflict!=null)?.Conflict;
                    Report(pending.Count>0?$"{pending.Count}개 대기 중"+(failures==0?"  ·  저장 확인 중":$"  ·  {lastError}  ·  자동 재시도"):
                        conflict!=null?"원본 보존  ·  NAS 사본 "+CloudRemote.DisplayName(Path.GetFileName(conflict)):
                        "변경 사항 확인 완료  ·  삭제는 반영하지 않습니다.");
                }
                catch(Exception) when(!token.IsCancellationRequested)
                {
                    Report("폴더 확인 보류  ·  잠시 후 재시도합니다.");
                    nextScan=Environment.TickCount64+10000;
                }
                int wait=pending.Count==0?15000:(int)Math.Clamp(nextRetry-Environment.TickCount64,1200,60000);
                if(await wake.WaitAsync(wait,token))await Task.Delay(450,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally{dav.Dispose();}
    }
    async Task<bool> TryFile(string path,CancellationToken token)
    {
        if(!File.Exists(path)||Ignored(Path.GetFileName(path)))return true;
        var parent=Path.GetDirectoryName(path)!;
        if(string.Equals(parent,root,StringComparison.OrdinalIgnoreCase))return true;
        var rel=Node.Child(resolve(parent),Path.GetFileName(path));
        var local=Cf.Inspect(path,rel,account.Key,false);
        if(local==null)return true;
        var old=Get(rel);
        if(local.ReadOnly&&local.Item!=null)
        {
            File.SetAttributes(path,File.GetAttributes(path)&~FileAttributes.ReadOnly);
            return false;
        }
        if(local.Online)return true;
        if(old!=null&&old.Attempt==null&&old.Id==local.Id&&old.Bytes==local.Length&&old.Stamp==local.Stamp)
        {
            if(old.NeedsMark)Mark(path,rel,local,old);
            return true;
        }
        if(!settling.TryGetValue(path,out var last)||last.Info!=local)
        {
            settling[path]=(local,Environment.TickCount64);
            return false;
        }
        if(Environment.TickCount64-last.Since<1100)return false;
        bool pristine=local.Clean&&local.Item is {} item&&item.Size==local.Length&&
            (item.Time==0||DateTimeOffset.FromFileTime(local.Stamp).ToUnixTimeSeconds()==item.Time);
        if(pristine&&old?.Hash==null&&old?.Attempt==null&&local.Length>64*1024*1024)
        {
            await RememberVersion(local.Item!,token);
            return true;
        }
        // Native metadata queries must not issue overlapped completions on a
        // handle owned by the CLR asynchronous IO completion port.
        if(testMode)SyncTests.Note("opening "+rel);
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,
            FileOptions.SequentialScan);
        if(Cf.Inspect(path,rel,account.Key,false,stream.SafeFileHandle)!=local||
            resolve(parent)!=rel[..rel.LastIndexOf('/')])return false;
        if(testMode)SyncTests.Note("read stable handle "+rel);
        var hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,token));
        if(testMode)SyncTests.Note("digest "+rel);
        old=Get(rel);
        if(old?.Attempt==null&&(old?.Hash==hash||old?.Hash==null&&pristine))
        {
            Set(rel,new(local.Id,local.Length,local.Stamp,hash,old?.Tag,Conflict:old?.Conflict));
            return true;
        }
        var alternate=old?.Attempt==hash&&old.Alternate!=null?old.Alternate:OtherName(rel);
        var intent=(old??new Entry(0,-1,0,null,null)) with{Attempt=hash,Alternate=alternate};
        Set(rel,intent);
        token.ThrowIfCancellationRequested();
        sending=true;
        Report("전송 중  ·  "+CloudRemote.DisplayName(Path.GetFileName(rel)));
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromHours(6));
        var sent=await dav.Send(rel,stream,hash,old?.Hash,old?.Tag,old?.Attempt,alternate,budget.Token);
        token.ThrowIfCancellationRequested();
        var done=new Entry(local.Id,local.Length,local.Stamp,hash,sent.Conflict?null:sent.Remote.Tag,
            Conflict:sent.Conflict?sent.Path:null,NeedsMark:!sent.Conflict,RemoteTime:sent.Remote.Time);
        Set(rel,done);
        await stream.DisposeAsync();
        if(!sent.Conflict)Mark(path,rel,local,done);
        return true;
    }
    void Mark(string path,string rel,Cf.Local local,Entry done)
    {
        if(testMode)SyncTests.Note("updating placeholder "+rel);
        Cf.MarkUploaded(path,rel,account.Key,local,done.RemoteTime);
        if(testMode)SyncTests.Note("updated placeholder "+rel);
        Set(rel,done with{NeedsMark=false});
    }
    internal void Disable()
    {
        lock(gate){book=book with{Enabled=false};Commit();}
        Dispose();
    }
    public void Dispose()
    {
        lock(gate){if(stopped)return;stopped=true;}
        provider.Writable=false;provider.BeforeRead=null;
        watcher.Dispose();end.Cancel();
    }
}
