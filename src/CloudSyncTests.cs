using System.Net;
using System.Net.Http.Headers;
namespace Drive.Cloud;

internal static class SyncTests
{
    internal static void Note(string message)
    {
        if(Environment.GetEnvironmentVariable("DG_TEST_TRACE") is not {Length:>0} path)return;
        lock(typeof(SyncTests))try{File.AppendAllText(path,DateTime.UtcNow.ToString("HH:mm:ss")+" "+message+Environment.NewLine);}catch(IOException){}
    }
    // A conditional server that can change a file between HEAD and PUT, go
    // offline or drop the reply after storing the body. No production addresses.
    sealed class Server:HttpMessageHandler
    {
        public byte[]? Data;
        public int Revision,Written;
        public bool Lost,Race,Offline,Weak;
        public readonly List<byte[]> Copies=[];
        public string Tag=>"\"v"+Revision+"\"";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            if(Offline)throw new HttpRequestException("offline");
            var path=Uri.UnescapeDataString(req.RequestUri!.AbsolutePath);
            bool copy=path.Contains("(PC ");
            if(!copy&&path!="/가족 사진/보고서 1% #.txt")throw new InvalidDataException("unexpected path "+path);
            var data=copy?null:Data;
            if(req.Method==HttpMethod.Put)
            {
                if(copy&&req.Headers.IfMatch.Count>0)return new(HttpStatusCode.PreconditionFailed);
                if(Race){Race=false;Data=[66];Revision++;}
                var match=req.Headers.IfMatch.SingleOrDefault();
                if(match!=null)
                {
                    if(match.IsWeak||match.Tag=="*")throw new InvalidDataException("unsafe write");
                    if(match.Tag!=Tag)return new(HttpStatusCode.PreconditionFailed);
                }
                else if(req.Headers.IfNoneMatch.Single().Tag!="*"||data!=null)
                    throw new InvalidDataException("unsafe create");
                data=await req.Content!.ReadAsByteArrayAsync(ct);
                if(copy)Copies.Add(data);
                else{Data=data;Written++;Revision++;}
                if(Lost){Lost=false;throw new HttpRequestException("dropped after PUT");}
            }
            if(data==null)return new(HttpStatusCode.NotFound);
            var r=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
            if(!Weak)r.Headers.ETag=new EntityTagHeaderValue(Tag);
            return r;
        }
    }
    static void Check(bool test,string phase){if(!test)throw new Exception("FAIL sync "+phase);}
    internal static async Task Protocol(Account account,CancellationToken ct)
    {
        var server=new Server();
        using var dav=new SyncDav(account,server);
        const string file="가족 사진/보고서 1% #.txt", alt="가족 사진/보고서 (PC 1).txt";
        static string Hash(byte b)=>Convert.ToHexString(SHA256.HashData([b]));
        async Task<SyncDav.Result> Send(byte b,string? hash=null,string? tag=null,string? attempt=null)
        {
            using var stream=new MemoryStream([b]);
            return await dav.Send(file,stream,Hash(b),hash,tag,attempt,alt,ct);
        }
        var first=await Send(1);
        Check(!first.Conflict&&server.Data![0]==1,"create");
        var update=await Send(2,Hash(1),first.Remote.Tag);
        Check(!update.Conflict&&server.Data![0]==2,"edit");
        server.Offline=true;
        try{await Send(3,Hash(2),update.Remote.Tag);throw new Exception("FAIL offline");}catch(HttpRequestException){}
        server.Offline=false;server.Lost=true;
        try{await Send(3,Hash(2),update.Remote.Tag);throw new Exception("FAIL uncertain");}catch(HttpRequestException){}
        var retry=await Send(3,Hash(2),update.Remote.Tag,Hash(3));
        Check(!retry.Conflict&&server.Written==3&&server.Copies.Count==0,"acknowledgment loss");
        server.Race=true;
        Check((await Send(4,Hash(3),retry.Remote.Tag)).Conflict&&server.Data![0]==66&&server.Copies.Single()[0]==4,"412");
        server.Weak=true;
        Check((await Send(5,Hash(66))).Conflict&&server.Data![0]==66,"no strong tag");
        Check((await Send(6)).Conflict&&server.Data![0]==66,"existing name");
        Check(ExplorerSync.Ignored("~$doc.xlsx")&&ExplorerSync.Ignored("save.tmp")&&!ExplorerSync.Ignored("보고서.docx"),"filter");
    }

    sealed class Cable:DelegatingHandler
    {
        internal volatile bool Offline;
        internal int Failed,Sent;
        internal Cable():base(new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false}){}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            if(Offline){Interlocked.Increment(ref Failed);throw new HttpRequestException("disconnected");}
            // rclone serve webdav does not enforce If-Match for PUT. This test
            // adapter supplies that missing precondition for the success case.
            // A second real endpoint check below uses unmodified rclone.
            if(req.Method==HttpMethod.Put&&req.Headers.IfMatch.Any(t=>t.Tag.StartsWith("\"dg-")))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PreconditionFailed));
            if(req.Method==HttpMethod.Put)Interlocked.Increment(ref Sent);
            return base.SendAsync(req,ct);
        }
    }
    internal static async Task Explorer(CloudRoot root,string dir,byte[] secret,Account remote,string serverDir,CancellationToken ct)
    {
        string parent="가족 사진",name="원본 이름 100% #.txt",path=Path.Combine(dir,name),dest=Path.Combine(serverDir,name);
        string state=Path.Combine(Path.GetTempPath(),"DG-outbox-"+Guid.NewGuid().ToString("N")+".dpapi");
        var a=remote with{Key=secret};
        var cable=new Cable();
        string Resolve(string p)=>p==dir&&Cf.MatchesDirectory(p,parent,secret)?parent:throw new InvalidDataException();
        ExplorerSync Start()=>new(a,Path.GetDirectoryName(dir)!,root,Resolve,()=>{},state,cable);
        Note("start NTFS sync");
        var engine=Start();
        async Task Until(Func<bool> condition,string phase)
        {
            for(int i=0;i<95;i++)
            {
                ct.ThrowIfCancellationRequested();
                if(condition()){Note("verified "+phase);return;}
                await Task.Delay(150,ct);
            }
            Note("timeout "+phase+" "+engine.Status+" puts="+cable.Sent);
            throw new Exception("FAIL sync "+phase+" "+engine.Status+" puts="+cable.Sent);
        }
        bool Has(string text){try{return File.Exists(dest)&&File.ReadAllText(dest)==text&&!engine.Sending;}catch(IOException){return false;}}
        try
        {
            await File.WriteAllTextAsync(path,"one",ct);
            await Until(()=>Has("one")&&Cf.MatchesEntry(path,parent+"/"+name,secret,false),"insert");
            await File.WriteAllTextAsync(path,"second",ct);
            await Until(()=>Has("second"),"save in place");
            cable.Offline=true;
            File.WriteAllText(path+".tmp","third");
            File.Move(path+".tmp",path,true);
            await Until(()=>cable.Failed>0,"disconnected");
            Check(Has("second"),"offline changed NAS");
            engine.Dispose();
            cable=new Cable();
            engine=Start();
            await Until(()=>Has("third"),"restart");
            cable.Offline=true;
            File.WriteAllText(path,"fourth");
            await Until(()=>cable.Failed>0,"outage");
            cable.Offline=false;
            engine.Retry();
            await Until(()=>Has("fourth"),"network recovery");
            File.Delete(path);
            await Task.Delay(1500,ct);
            Check(Has("fourth")&&cable.Sent==2,"local deletion or repeat");
            engine.Disable();
            using var raw=new SyncDav(a,new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false});
            var current=await raw.Head(parent+"/"+name,ct);
            using var trial=new MemoryStream("separate"u8.ToArray());
            var result=await raw.Send(parent+"/"+name,trial,Convert.ToHexString(SHA256.HashData(trial.ToArray())),
                null,current!.Tag,null,parent+"/원본 이름 (PC probe).txt",ct);
            Check(result.Conflict&&Has("fourth")&&File.ReadAllText(Path.Combine(serverDir,"원본 이름 (PC probe).txt"))=="separate","noncompliant WebDAV");
            Note("verified noncompliant server retained original");
            Note("verified stop");
        }
        finally
        {
            engine.Dispose();
            foreach(var f in Directory.GetFiles(serverDir).Where(p=>Path.GetFileName(p).StartsWith("원본 이름")))File.Delete(f);
            foreach(var f in new[]{path,path+".tmp",state,state+".tmp"})if(File.Exists(f))File.Delete(f);
        }
    }
}
