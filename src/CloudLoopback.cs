using System.Text.RegularExpressions;

namespace Drive.Cloud;
internal static class CloudLoopback
{
    // A throwaway, authenticated local WebDAV endpoint. No public network, accounts or persistent configuration.
    internal static async Task Run()
    {
        var id=Guid.NewGuid();
        string dir=Path.Combine(Path.GetTempPath(),"DG-Web-"+id.ToString("N"));
        string sub=Path.Combine(dir,"가족 사진");
        Directory.CreateDirectory(sub);
        string name="영상 100% #1.bin";
        var file=Path.Combine(sub,name);
        var password=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        byte[] content=RandomNumberGenerator.GetBytes(9*1024*1024+179);
        await File.WriteAllBytesAsync(file,content);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(155));
        var ct=timeout.Token;
        var exe=new Rclone(Path.Combine(AppContext.BaseDirectory,"tools","rclone.exe"));
        var si=exe.Command("serve","webdav",dir,"--addr","127.0.0.1:0","--dir-cache-time","0s","--poll-interval","0s");
        si.Environment["RCLONE_USER"]="test";si.Environment["RCLONE_PASS"]=password;
        using var p=Process.Start(si)!;
        try
        {
            string address="";
            while(await p.StandardError.ReadLineAsync(ct) is {} line)
            {
                var m=Regex.Match(line,@"http://127\.0\.0\.1:\d+");
                if(!m.Success)continue;
                address=m.Value+"/";break;
            }
            if(address.Length==0)throw new Exception("FAIL local server");
            _=p.StandardError.ReadToEndAsync(ct);
            var account=new Account(id,"demo",address,"test",password,null,RandomNumberGenerator.GetBytes(32),["가족 사진"]);
            await SyncTests.Protocol(account,ct);
            SyncTests.Note("conditional PUT, conflicts, dropped response verified");
            using var rc=await CloudRemote.Start(account,ct,true);
            var folder=(await rc.Folders(ct)).Single();
            var item=(await rc.List(folder.Relative,ct)).Single();
            if(item.Name!=name || item.Size!=content.Length)throw new Exception("FAIL WebDAV directory");
            long pos=4096;
            await rc.Read(item,pos,item.Size,(b,n)=>
            {
                if(!content.AsSpan((int)pos,n).SequenceEqual(b.AsSpan(0,n)))throw new Exception("FAIL WebDAV data");
                pos+=n;
            },ct);
            if(pos!=content.Length)throw new Exception("FAIL WebDAV length");
            if(rc.Transfers!=10)throw new Exception("FAIL block count");
            var back=await rc.List(folder.Relative,ct);
            using var second=await CloudRemote.Start(account,ct,true);
            for(int i=0;i<256;i++)
            {
                int off=i*4096;
                await second.Read(back.Single(),off,off+4096,(b,n)=>{
                    if(n!=4096||!content.AsSpan(off,n).SequenceEqual(b.AsSpan(0,n)))throw new Exception("FAIL page");
                },ct);
            }
            if(second.Transfers!=1)throw new Exception("FAIL coalescing");
            // Send two explicit copies of the same test file. Only a private
            // loopback server, never an existing user's NAS, is used here.
            async Task Copies(CloudRoot? root,string? localDir,byte[]? secret)
            {
                var created=new List<string>();
                try
                {
                    for(int i=0;i<2;i++)
                    {
                        var progress=new List<int>();
                        var copy=await CloudUpload.Put(account,folder.Relative,file,progress.Add,ct,true);
                        created.Add(copy);
                        if(copy==name||progress.Last()!=100||!progress.SequenceEqual(progress.Order())||
                           !(await File.ReadAllBytesAsync(Path.Combine(sub,copy),ct)).SequenceEqual(content))
                            throw new Exception("FAIL upload or progress");
                    }
                    if(created.Distinct().Count()!=2||!(await File.ReadAllBytesAsync(file,ct)).SequenceEqual(content))
                        throw new Exception("FAIL overwrite");
                    if(root==null)return;
                    string Resolve(string dirPath)=>Cf.MatchesDirectory(dirPath,folder.Relative,secret!)?
                        folder.Relative:throw new InvalidDataException();
                    var watch=new FolderWatch(localDir!,folder.Relative);
                    Task<int> Discover(string path,CancellationToken token)=>FolderWatch.AddNew(path,Resolve,rc,root,token);
                    await watch.Check(Discover);
                    if(!watch.Status.Contains("새 항목 2개")||created.Any(n=>!File.Exists(Path.Combine(localDir!,n)))||
                        await Discover(localDir!,ct)!=0)throw new Exception("FAIL automatic refresh "+watch.Status);
                    await SyncTests.Explorer(root,localDir!,secret!,account,sub,ct);
                }
                finally
                {
                    foreach(string copy in created)
                    {
                        File.Delete(Path.Combine(sub,copy));
                        if(localDir==null)continue;
                        string child=Path.Combine(localDir,copy);
                        if(File.Exists(child)){File.SetAttributes(child,FileAttributes.Normal);File.Delete(child);}
                    }
                }
            }
            int calls=0;
            var schedule=new FolderWatch("demo","demo");
            Task<int> Count(string path,CancellationToken token)=>Task.FromResult(++calls);
            await schedule.Check(Count);
            await schedule.Check(Count);
            if(calls!=1||schedule.IsDue(Environment.TickCount64+295000)||!schedule.IsDue(Environment.TickCount64+301000))
                throw new Exception("FAIL 5 minute cadence");
            schedule.Cancel();
            if(schedule.IsDue(long.MaxValue))throw new Exception("FAIL disable automatic refresh");
            if(OperatingSystem.IsWindows())
            {
                using var provider=await CloudRemote.Start(account,ct,true);
                // Verify a separate consumer really retrieved the original data through
                // NTFS, Cloud Files callbacks AND the WebDAV transport in one pass.
                CloudTests.Real(SyncTests.Note,provider,content,Copies);
                if(provider.Transfers<10 || provider.Transfers>40)throw new Exception("FAIL integrated WebDAV reads "+provider.Transfers);
            }
            else await Copies(null,null,null);
            await File.WriteAllTextAsync(file,"changed",ct);
            try {await rc.Read(item,0,item.Size,(_,_)=>{},ct);throw new Exception("FAIL stale item");}
            catch(CloudError){}
        }
        finally
        {
            if(!p.HasExited)p.Kill();
            await p.WaitForExitAsync();
            File.Delete(file);Directory.Delete(sub);Directory.Delete(dir);
        }
    }
}
