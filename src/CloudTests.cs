namespace Drive.Cloud;

// Local-only diagnostic. Uses a new private folder and generated content, never a user's NAS.
internal sealed class CloudTests:ISource
{
    readonly byte[] data=RandomNumberGenerator.GetBytes(3*1024*1024+53);
    int reads,lists;
    public Task<IReadOnlyList<Node>> List(string relative,CancellationToken token)
    {
        Interlocked.Increment(ref lists);
        Require(relative=="가족 사진","unexpected directory");
        return Task.FromResult<IReadOnlyList<Node>>([new("가족 사진/영상 100% #1.bin",false,data.Length,1720301000)]);
    }
    public async Task Read(Node node,long start,long end,Action<byte[],int> accept,CancellationToken token)
    {
        Require(node.Relative=="가족 사진/영상 100% #1.bin","identity");
        Interlocked.Increment(ref reads);
        using var stream=new MemoryStream(data);
        stream.Position=start;
        await ReadPlan.Deliver(stream,start,end,accept,token);
    }
    static void Require(bool ok,string why){if(!ok)throw new Exception("FAIL "+why);}
    internal static void Basic()
    {
        Cf.Layout();
        var key=RandomNumberGenerator.GetBytes(32);
        var node=new Node("가족 사진/video #1 (100%).mp4",false,12_010_500_000,1739702119);
        var bytes=node.Encode(key);
        Require(Node.Decode(bytes,key)==node,"roundtrip");
        bytes[^1]^=128;
        try { Node.Decode(bytes,key); throw new Exception("forged identity"); }catch(InvalidDataException){}
        foreach(var bad in new[]{"..",".","c:","a\\b","a/b","COM1.dat","desktop.ini","a.","x ","Nul","A|B",""})Require(!Node.Valid(bad),"path");
        foreach(var bad in new[]{"http://nas/","https://user:pw@host/","https://test/#a","https://host/?secret=1"})
        {try{Account.Url(bad);throw new Exception("URL");}catch(CloudError){}}
        Require(Account.Url("https://nas.example.com:443/")=="https://nas.example.com/","default HTTPS port");
        Require(Account.Url("https://example.org:8443")=="https://example.org:8443/","custom HTTPS port");
        var sample=JsonSerializer.SerializeToElement(new object[]{
            new{Name="desktop.ini",IsDir=false,Size=100},new{Name="a:b",IsDir=false,Size=1},
            new{Name="CON.txt",IsDir=false,Size=12},new{Name="문서",IsDir=true,Path="다른 폴더/문서"},
            new{Name="크기 없음",IsDir=false,Size=-1},new{Name="Backup",IsDir=true,Path="Media/Backup"}});
        var clean=CloudRemote.ParseListing("home:","Media",sample,out var why);
        Require(clean.Single().Relative=="Media/Backup"&&why?.Count==5&&
            new[]{"desktop.ini","설정 파일","장치 예약","문자 포함","일치하지","크기를"}.All(why.Details.Contains),"exclusions");
        Require(CloudRemote.DisplayName("a\n\u202ed").Contains("\\u202E"),"display control characters");
        Require(Node.Escaped("a b/%#")=="a%20b/%25%23","URL escaping");
        Require(!node.Matches(node with{Size=3})&&!node.Matches(node with{Time=node.Time+1}),"version mismatch");
        Require(ReadPlan.End(4_294_967_296,long.MaxValue,5_002_000_000)==5_002_000_000,"64 bit range");
        Require(ReadPlan.End(4096,4096,4097)==4097,"EOF");
        var content=RandomNumberGenerator.GetBytes(700019);
        using var outStream=new MemoryStream();
        ReadPlan.Deliver(new MemoryStream(content),0,content.Length,(b,n)=>outStream.Write(b,0,n),default).GetAwaiter().GetResult();
        Require(outStream.ToArray().SequenceEqual(content),"unaligned tail");
        try{ReadPlan.Deliver(new MemoryStream(content),0,content.Length+1,(_,_)=>{},default).GetAwaiter().GetResult();throw new Exception("truncated");}catch(EndOfStreamException){}
    }
    internal static void Real(Action<string> note,ISource? remote=null,byte[]? expected=null,
        Func<CloudRoot,string,byte[],Task>? checkAdditions=null)
    {
        var src=new CloudTests();
        var source=remote??src;
        expected??=src.data;
        var id=Guid.NewGuid();
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Damgowa-Check-"+id.ToString("N"));
        Directory.CreateDirectory(root);
        var secret=RandomNumberGenerator.GetBytes(32);
        var path=Path.Combine(root,"가족 사진","영상 100% #1.bin");
        try
        {
            using(var c=new CloudRoot(root,id,secret,source))
            {
                int traces=0;
                c.Trace=s=>{if(Interlocked.Increment(ref traces)<=8)note(s);};
                c.Problem+=ex=>note("callback: "+UserMessage.For(ex));
                note("PASS register/connect");
                Require(Cf.Owns(root,id),"sync root identity");
                c.Add(root,[new("가족 사진",true,0,1720301000)]);
                Require(Cf.MatchesDirectory(Path.Combine(root,"가족 사진"),"가족 사진",secret),"folder ownership");
                note("PASS top directory");
                // The sync provider itself can bypass recalls. Use an independent Explorer-like consumer.
                var launch=new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=false,CreateNoWindow=true};
                foreach(string a in new[]{"--cf-reader",id.ToString("N"),Convert.ToHexString(SHA256.HashData(expected)),
                    Convert.ToHexString(SHA256.HashData(expected.AsSpan(2*1024*1024+13,25008)))})launch.ArgumentList.Add(a);
                using var child=Process.Start(launch)!;
                if(!child.WaitForExit(75000)){child.Kill();throw new Exception("FAIL reader timeout");}
                note($"Reader exit {child.ExitCode:X8}, directory callbacks {src.lists}, data callbacks {src.reads}");
                Require(child.ExitCode==0&&(remote!=null||src.lists>0&&src.reads>0),"external read");
                Require(Cf.MatchesEntry(path,"가족 사진/영상 100% #1.bin",secret,false),"file identity");
                Require(!Cf.MatchesEntry(path,"가족 사진/영상.mp4",secret,false),"foreign player file");
                checkAdditions?.Invoke(c,Path.GetDirectoryName(path)!,secret).GetAwaiter().GetResult();
                note("PASS FETCH_PLACEHOLDERS");
                note("PASS FETCH_DATA seek, EOF and SHA-256");
            }
            using(var again=new CloudRoot(root,id,secret,source))
                Require(File.Exists(path),"reconnect");
            note("PASS disconnect and reconnect");
        }
        finally
        {
            if(Cf.Owns(root,id)) Cf.Unregister(root,id);
            if(File.Exists(path)){File.SetAttributes(path,FileAttributes.Normal);File.Delete(path);}
            if(Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!);
            Directory.Delete(root);
        }
        note("PASS unregister");
    }

    static int Reader(string[] args)
    {
        if(args.Length!=4 || !Guid.TryParseExact(args[1],"N",out var id))return 8;
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Damgowa-Check-"+id.ToString("N"),"가족 사진","영상 100% #1.bin");
        try
        {
            if(Directory.GetFiles(Path.GetDirectoryName(path)!).Length!=1)return 10;
            using var f=File.OpenRead(path);
            f.Position=2*1024*1024+13;
            byte[] b=new byte[25008];f.ReadExactly(b);
            if(Convert.ToHexString(SHA256.HashData(b))!=args[3])return 11;
            f.Position=0;
            return Convert.ToHexString(SHA256.HashData(f))==args[2]?0:12;
        }
        catch(Exception e){return e.HResult;}
    }

    public static int Main(string[] args)
    {
        if(args.FirstOrDefault()=="--cf-reader")return Reader(args);
        var result=Path.Combine(Path.GetTempPath(),"Damgowa-Cloud-ARM64-check.txt");
        var sync=new object();
        void Note(string s){lock(sync) File.AppendAllText(result,s+Environment.NewLine);}
        File.WriteAllText(result,"Damgowa Drive 1.0.0-beta.5 · "+RuntimeInformation.ProcessArchitecture+Environment.NewLine);
        try {Basic(); Note("PASS ABI, names, signatures, integrity and range checks"); Real(Note);Note("PASS Cloud Files");return 0;}
        catch(Exception e){Note("FAIL "+e.GetType().Name+" "+(e is CloudError||e.Message.StartsWith("FAIL")?e.Message:$"0x{e.HResult:X8}"));return 1;}
    }
}
