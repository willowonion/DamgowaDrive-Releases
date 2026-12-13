using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Drive.Cloud;

// Retain a single authenticated, loopback-only rclone worker for this account.
// No mount, remote mutation, global rclone configuration or external listener.
internal sealed class CloudRemote:ISource,IDisposable
{
    readonly Account account;
    readonly Process worker;
    readonly HttpClient rc;
    readonly SafeFileHandle? job;
    readonly CancellationTokenSource lifetime=new();
    readonly SemaphoreSlim probes=new(1,1);
    readonly string rcPassword=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    readonly TaskCompletionSource<int> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    long nextProbe;
    volatile bool local;
    bool disposed;
    internal string Route=>local?"SMB · 로컬 네트워크":"WebDAV · HTTPS";
    internal event Action<string>? Message;
    // Per connection, in memory only. A background enumeration must not replace
    // transfer progress or make a skipped desktop.ini look like a failed connection.
    internal sealed record Exclusions(int Count,string Details);
    internal volatile Exclusions? LastSkipped;
    internal event Action? ExclusionsChanged;
    internal bool Running=>!disposed&&!worker.HasExited;
    static readonly string Bin=Path.Combine(AppContext.BaseDirectory,"tools","rclone.exe");
    static readonly string Fingerprint="1de2dd43c0345bcb279917af88ff54bc3a00fe178433d0f490f0348f8cb89028";
    [DllImport("kernel32.dll",SetLastError=true)]static extern SafeFileHandle CreateJobObjectW(nint attr,nint name);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(SafeFileHandle h,int cls,byte[] info,int size);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(SafeFileHandle job,nint process);
    static SafeFileHandle Bind(Process p)
    {
        var handle=CreateJobObjectW(0,0);
        byte[] info=new byte[144]; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on 64-bit Windows
        BitConverter.GetBytes(0x2000).CopyTo(info,16); // KILL_ON_JOB_CLOSE
        if(handle.IsInvalid||!SetInformationJobObject(handle,9,info,info.Length)||!AssignProcessToJobObject(handle,p.Handle))
        {
            handle.Dispose();
            throw new CloudError("rclone 프로세스를 앱에 연결하지 못했습니다.");
        }
        return handle;
    }
    static void VerifyTool()
    {
        if(!File.Exists(Bin))throw new CloudError("tools 폴더가 없습니다. ZIP 전체를 다시 풀어 주세요.");
        using var f=File.OpenRead(Bin);
        if(!Convert.ToHexString(SHA256.HashData(f)).Equals(Fingerprint,StringComparison.OrdinalIgnoreCase))
            throw new CloudError("rclone 실행 파일이 배포본과 다릅니다. ZIP을 확인하세요.");
    }
    static async Task<string> Obscure(Rclone engine,string pass,CancellationToken token)
    {
        using var process=Process.Start(engine.Command("obscure","-"))!;
        try
        {
            await process.StandardInput.WriteLineAsync(pass);process.StandardInput.Close();
            var s=await process.StandardOutput.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            if(process.ExitCode!=0 || s.Trim().Length==0)throw new CloudError("계정 준비에 실패했습니다.");
            return s.Trim();
        }
        finally{if(!process.HasExited) process.Kill();}
    }
    static HttpClient Client()=>new(new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false,
        ConnectTimeout=TimeSpan.FromSeconds(5),MaxConnectionsPerServer=8}){Timeout=TimeSpan.FromSeconds(30)};
    CloudRemote(Account cfg,Rclone engine,string pass)
    {
        account=cfg;
        var si=engine.Command("rcd","--rc-addr","127.0.0.1:0","--rc-serve","--rc-no-auth=false","--log-level","NOTICE",
            "--buffer-size","2Mi","--contimeout","5s","--timeout","18s","--low-level-retries","1","--retries","1","--stats","0");
        si.Environment["RCLONE_RC_USER"]="drive";si.Environment["RCLONE_RC_PASS"]=rcPassword;
        void Set(string key,string value)=>si.Environment["RCLONE_CONFIG_"+key]=value;
        Set("DAV_TYPE","webdav"); Set("DAV_URL",cfg.Dav);Set("DAV_VENDOR","other");Set("DAV_USER",cfg.User);Set("DAV_PASS",pass);
        if(cfg.Lan is {} lan)
        {
            Set("HOME_TYPE","smb");Set("HOME_HOST",lan.Ip);Set("HOME_USER",cfg.User);Set("HOME_PASS",pass);
        }
        rc=Client();
        rc.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes("drive:"+rcPassword)));
        worker=new Process{StartInfo=si};
        worker.ErrorDataReceived+=(_,e)=>
        {
            if(ready.Task.IsCompleted)return;
            if(e.Data==null){ready.TrySetException(new CloudError("rclone을 시작할 수 없습니다."));return;}
            var m=Regex.Match(e.Data,@"Serving remote control on http://127\.0\.0\.1:(\d+)/");
            if(m.Success&&int.TryParse(m.Groups[1].Value,out var p))ready.TrySetResult(p);
        };
        try
        {
            worker.Start();
            if(OperatingSystem.IsWindows())job=Bind(worker);
            worker.StandardInput.Close();worker.BeginErrorReadLine();worker.BeginOutputReadLine();
        }
        catch {Dispose();throw;}
    }
    internal static async Task<CloudRemote> Start(Account cfg,CancellationToken token,bool loopbackTest=false)
    {
        if(!loopbackTest || !new Uri(cfg.Dav).IsLoopback)Account.Url(cfg.Dav);
        if(cfg.User.Trim().Length==0 || cfg.Password.Length==0 || (cfg.User+cfg.Password).Any(char.IsControl))
            throw new CloudError("NAS 계정과 비밀번호를 확인하세요.");
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(22));
        await Task.Run(VerifyTool,timer.Token);
        var engine=new Rclone(Bin);
        string encoded=await Obscure(engine,cfg.Password,timer.Token);
        var remote=new CloudRemote(cfg,engine,encoded);
        try
        {
            int port=await remote.ready.Task.WaitAsync(timer.Token);
            remote.rc.BaseAddress=new Uri($"http://127.0.0.1:{port}/");
            using var client=Client();
            using var unauth=await client.GetAsync(new Uri(remote.rc.BaseAddress,"*"),timer.Token);
            if(unauth.StatusCode!=HttpStatusCode.Unauthorized)throw new CloudError("rclone 접근 보호를 확인하지 못했습니다.");
            var pid=await remote.Call("core/pid",new{},timer.Token);
            if(pid.GetProperty("pid").GetInt32()!=remote.worker.Id)throw new InvalidDataException();
            await remote.Probe(true,timer.Token);
            return remote;
        }
        catch{remote.Dispose();throw;}
    }
    async Task<JsonElement> Call(string method,object parameters,CancellationToken token)
    {
        using var request=new StringContent(JsonSerializer.Serialize(parameters),Encoding.UTF8,"application/json");
        using var result=await rc.PostAsync(method,request,token);
        if(!result.IsSuccessStatusCode)throw new CloudError("NAS에서 요청을 처리하지 못했습니다. 주소, 계정, 공유 권한을 확인하세요.");
        using var body=JsonDocument.Parse(await result.Content.ReadAsStreamAsync(token));
        return body.RootElement.Clone();
    }
    internal async Task Probe(bool force,CancellationToken ct)
    {
        if(account.Lan is not {} binding || (!force && Environment.TickCount64<Interlocked.Read(ref nextProbe)))return;
        await probes.WaitAsync(ct);
        try
        {
            if(!force && Environment.TickCount64<Interlocked.Read(ref nextProbe))return;
            bool valid=false;
            try { valid=await LocalNas.ProblemAsync(binding)==null; }
            catch (Exception) {valid=false;}
            ct.ThrowIfCancellationRequested();
            local=valid;
            Interlocked.Exchange(ref nextProbe,Environment.TickCount64+15000);
        }
        finally{probes.Release();}
    }
    internal void Invalidate(){local=false;Interlocked.Exchange(ref nextProbe,0);}
    bool CanUseLan(string path)
    {
        if(!local || account.Lan is not {} binding)return false;
        try
        {
            if(path.Length>0) LanBinding.ValidateShare(path.Split('/')[0]);
            LocalNas.VerifyImmediately(binding);
            return true;
        }
        catch{return false;}
    }
    internal async Task<IReadOnlyList<Node>> Folders(CancellationToken token)
    {
        var items=await List("",token);
        return items.Where(f=>f.Directory).ToArray();
    }
    public async Task<IReadOnlyList<Node>> List(string relative,CancellationToken token)
    {
        using var t=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);
        await Probe(false,t.Token);
        if(CanUseLan(relative))
        {
            try{return await ListFrom("home:",relative,t.Token);}
            catch when(!t.IsCancellationRequested) {Fallback();}
        }
        return await ListFrom("dav:",relative,t.Token);
    }
    internal void PreferWeb(){local=false;Interlocked.Exchange(ref nextProbe,Environment.TickCount64+30000);}
    void Fallback()
    {
        local=false;
        Interlocked.Exchange(ref nextProbe,Environment.TickCount64+30000);
        Message?.Invoke("SMB를 사용할 수 없어 같은 경로의 WebDAV로 전환했습니다.");
    }
    internal static string DisplayName(string raw)
    {
        var s=new StringBuilder();
        foreach(char c in raw.Take(260))
            if(char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)
                s.Append($"\\u{(int)c:X4}");
            else s.Append(c);
        return s.Length==0?"(빈 이름)":s.ToString()+(raw.Length>260?"…":"");
    }
    internal static IReadOnlyList<Node> ParseListing(string fs,string parent,JsonElement list,out Exclusions? report)
    {
        var nodes=new Dictionary<string,Node>(StringComparer.OrdinalIgnoreCase);
        var reasons=new List<string>();
        int skipped=0;
        foreach(var entry in list.EnumerateArray())
        {
            string name=entry.TryGetProperty("Name",out var n)&&n.ValueKind==JsonValueKind.String?n.GetString()!:"";
            var reason=Node.NameIssue(name);
            bool dir=entry.TryGetProperty("IsDir",out var d)&&d.ValueKind==JsonValueKind.True;
            long size=0;
            if(reason==null&&entry.TryGetProperty("Path",out var path)&&
                (path.ValueKind!=JsonValueKind.String||path.GetString()!=Node.Child(parent,name)&&path.GetString()!=name))
                reason="NAS의 경로와 이름이 일치하지 않음";
            if(reason==null&&d.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                reason="파일과 폴더를 구분할 수 없음";
            if(reason==null&&!dir&&(!entry.TryGetProperty("Size",out var length)||length.ValueKind!=JsonValueKind.Number||
                !length.TryGetInt64(out size)||size<0))
                reason="파일 크기를 확인할 수 없음";
            if(reason!=null)
            {
                if(++skipped<=25)reasons.Add($"「{DisplayName(name)}」  ·  {reason}");
                continue;
            }
            if(parent==""&&fs=="home:"&&name.EndsWith('$'))continue;
            long modified=entry.TryGetProperty("ModTime",out var m)&&m.ValueKind==JsonValueKind.String&&
                m.TryGetDateTimeOffset(out var mt)?Math.Max(0,mt.ToUnixTimeSeconds()):0;
            if(!nodes.TryAdd(name,new Node(Node.Child(parent,name),dir,size,modified)))
                throw new CloudError("대소문자만 다른 항목이 있어 이 폴더를 열 수 없습니다.");
        }
        if(skipped>25)reasons.Add($"외 {skipped-25}개");
        string folder=parent==""?"NAS 최상위":DisplayName(parent);
        report=skipped==0?null:new Exclusions(skipped,
            $"{(fs=="home:"?"SMB":"WebDAV")}   ·   {folder}\n\n"+string.Join("\n",reasons));
        return nodes.Values.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    async Task<IReadOnlyList<Node>> ListFrom(string fs,string parent,CancellationToken ct)
    {
        var result=await Call("operations/list",new{fs,remote=parent,opt=new{recurse=false,noMimeType=true}},ct);
        var items=ParseListing(fs,parent,result.GetProperty("list"),out var report);
        if(report!=null&&report!=LastSkipped)
        {
            LastSkipped=report;
            ExclusionsChanged?.Invoke();
        }
        return items;
    }
    async Task VerifyVersion(string fs,Node item,CancellationToken ct)
    {
        var result=await Call("operations/stat",new {fs,remote=item.Relative,opt=new{noMimeType=true}},ct);
        var data=result.GetProperty("item");
        if(data.ValueKind!=JsonValueKind.Object || data.GetProperty("Name").GetString()!=item.Name ||
           data.GetProperty("IsDir").GetBoolean())throw new CloudError("NAS의 파일을 찾지 못했습니다.");
        long size=data.GetProperty("Size").GetInt64();
        long mtime=data.TryGetProperty("ModTime",out var m)&&m.TryGetDateTimeOffset(out var mt)?Math.Max(0,mt.ToUnixTimeSeconds()):0;
        if(!item.Matches(new Node(item.Relative,false,size,mtime)))
            throw new CloudError("NAS의 파일이 변경되었습니다. 기존 파일에 섞이지 않도록 읽기를 중지했어요. 새 보관함을 만들어 주세요.");
    }
    // Windows often requests 4 KiB at a time. Share a single network fetch per
    // aligned MiB instead of making a stat + HTTP request for every page.
    const int BlockSize=1024*1024;
    sealed record Chunk(Task<byte[]> Data,long Created);
    readonly Dictionary<(Node,long,string),Chunk> blocks=new();
    internal int Transfers;
    internal void Trim()
    {
        lock(blocks)
        {
            foreach(var pair in blocks.ToArray())
                if(pair.Value.Data.IsCompleted && (Environment.TickCount64-pair.Value.Created>8000 ||
                    !pair.Value.Data.IsCompletedSuccessfully))blocks.Remove(pair.Key);
        }
    }
    Task<byte[]> Block(Node node,long start,string fs)
    {
        lock(blocks)
        {
            Trim();
            var k=(node,start,fs);
            if(blocks.TryGetValue(k,out var existing))return existing.Data;
            while(blocks.Count>=6)
            {
                var oldest=blocks.Where(x=>x.Value.Data.IsCompleted).OrderBy(x=>x.Value.Created).FirstOrDefault();
                if(oldest.Value==null)throw new CloudError("요청이 많습니다. 잠시 후 다시 열어 주세요.");
                blocks.Remove(oldest.Key);
            }
            var task=Load(node,start,fs);
            blocks[k]=new(task,Environment.TickCount64);
            return task;
        }
    }
    async Task<byte[]> Load(Node node,long start,string fs)
    {
        using var time=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        time.CancelAfter(TimeSpan.FromSeconds(35));
        var ct=time.Token;
        if(fs=="home:"&&!CanUseLan(node.Relative))throw new CloudError("네트워크 변경을 감지했습니다. 파일을 다시 열어 주세요.");
        await VerifyVersion(fs,node,ct);
        Interlocked.Increment(ref Transfers);
        int count=(int)Math.Min(BlockSize,node.Size-start);
        long end=start+count;
        using var req=new HttpRequestMessage(HttpMethod.Get,"["+fs+"]/"+Node.Escaped(node.Relative));
        req.Headers.Range=new RangeHeaderValue(start,end-1);
        using var response=await rc.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        var h=response.Content.Headers;
        bool partial=response.StatusCode==HttpStatusCode.PartialContent && h.ContentRange?.From==start &&
            h.ContentRange.To==end-1 && h.ContentRange.Length==node.Size;
        bool all=response.StatusCode==HttpStatusCode.OK && start==0 && end==node.Size;
        if(!(partial||all)||h.ContentLength!=count)throw new CloudError("NAS에서 올바른 파일 구간을 받지 못했습니다.");
        await using var s=await response.Content.ReadAsStreamAsync(ct);
        var data=GC.AllocateUninitializedArray<byte>(count);
        await s.ReadExactlyAsync(data,ct);
        return data;
    }
    public async Task Read(Node node,long start,long end,Action<byte[],int> accept,CancellationToken token)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);
        var ct=linked.Token;
        await Probe(false,ct);
        string fs=local?"home:":"dav:";
        for(long cursor=start;cursor<end;)
        {
            long first=cursor/BlockSize*BlockSize;
            byte[] block;
            try { block=await Block(node,first,fs).WaitAsync(ct); }
            catch when(fs=="home:" && !ct.IsCancellationRequested)
            {
                // Never combine data across transports if a version can't be compared.
                Fallback();
                if(node.Time==0)throw;
                fs="dav:";
                block=await Block(node,first,fs).WaitAsync(ct);
            }
            int skip=(int)(cursor-first);
            int n=(int)Math.Min(block.Length-skip,end-cursor);
            if(n<=0)throw new EndOfStreamException();
            ct.ThrowIfCancellationRequested();
            if(skip==0)accept(block,n);
            else
            {
                var temp=System.Buffers.ArrayPool<byte>.Shared.Rent(n);
                try{Buffer.BlockCopy(block,skip,temp,0,n);accept(temp,n);}
                finally{System.Buffers.ArrayPool<byte>.Shared.Return(temp,true);}
            }
            cursor+=n;
        }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;lifetime.Cancel();rc.Dispose();
        try{if(!worker.HasExited)worker.Kill();}catch{}
        job?.Dispose();worker.Dispose();
    }
}
