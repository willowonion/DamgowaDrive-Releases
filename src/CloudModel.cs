global using System.Net.Http;
using System.Buffers.Binary;
using System.Net;

namespace Drive.Cloud;

internal sealed class CloudError(string text):Exception(text);
internal static class UserMessage
{
    internal static string For(Exception e)=> e switch
    {
        CloudError => e.Message,
        DriveException d when d.Code=="LanPublic"=>"SMB는 신뢰하는 개인 네트워크에서 등록하세요.",
        DriveException =>"SMB 주소와 같은 네트워크인지 확인하세요. WebDAV만 쓰려면 로컬 IP를 비우세요.",
        OperationCanceledException =>"요청이 취소되었거나 연결 시간이 초과됐습니다.",
        DllNotFoundException or EntryPointNotFoundException=>"Windows Cloud Files API를 사용할 수 없습니다. Windows 11과 NTFS를 확인하세요.",
        UnauthorizedAccessException=>"Windows에서 폴더 접근을 거부했습니다.",
        CryptographicException=>"저장한 계정을 해독하지 못했습니다. 원래 Windows 계정으로 실행하세요.",
        HttpRequestException=>"연결에 실패했습니다. 주소, 인증서와 NAS 상태를 확인하세요.",
        _=>$"작업을 마치지 못했습니다. ({e.GetType().Name} · 0x{e.HResult:X8})"
    };
}
internal sealed record Account(Guid Id, string Label,string Dav,string User,string Password,LanBinding? Lan,byte[] Key,string[] Folders)
{
    internal static string Url(string raw)
    {
        string s=raw.Trim();
        if(!Uri.TryCreate(s,UriKind.Absolute,out var u)||u.Scheme!="https" || u.Host.Length==0 ||
           u.UserInfo!="" || u.Fragment!="" || u.Query!="" || s.Contains('\\') || s.Any(char.IsControl)
           || u.Port<1 || u.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            throw new CloudError("계정 정보 없이 https://로 시작하는 WebDAV 폴더 주소를 입력하세요.");
        return u.AbsoluteUri.TrimEnd('/')+"/";
    }
    public override string ToString()=>Label;
}
internal sealed record Node(string Relative,bool Directory,long Size,long Time)
{
    internal string Name=>Relative[(Relative.LastIndexOf('/')+1)..];
    static readonly UTF8Encoding Utf8=new(false,true);
    internal static bool Valid(string name)=>NameIssue(name)==null;
    internal static string? NameIssue(string name)
    {
        if(name.Length==0)return "이름이 비어 있음";
        if(name.Length>255)return "이름 길이 제한 초과";
        if(name.EndsWith('.')||name.EndsWith(' '))return "마지막 글자가 마침표 또는 공백";
        if(name.Any(char.IsControl))return "제어 문자 포함";
        if(name.IndexOfAny("\\/:*?\"<>|".ToCharArray())>=0)return "Windows 파일명에 쓸 수 없는 문자 포함";
        string stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if(stem is "NUL" or "CON" or "AUX" or "PRN" or "CONIN$" or "CONOUT$" ||
           (stem.Length==4 && stem[..3] is "LPT" or "COM" && "0123456789¹²³".Contains(stem[3])))return "Windows 장치 예약 이름";
        return name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase)?"탐색기 폴더 설정 파일이라 앱이 제외함":null;
    }
    internal static string Child(string dir,string name)
    {
        if(!Valid(name))throw new InvalidDataException();
        return dir.Length==0?name:dir+"/"+name;
    }
    internal static string Escaped(string path)=>string.Join('/',path.Split('/').Select(Uri.EscapeDataString));
    internal byte[] Encode(byte[] key)
    {
        if(Size<0||Time<0||Relative.Split('/').Any(x=>!Valid(x)))throw new InvalidDataException();
        int n=Utf8.GetByteCount(Relative);
        if(n>4047)throw new CloudError("폴더 경로가 너무 깁니다.");
        var data=new byte[49+n];
        data[32]=(byte)(Directory?1:0);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(33),Size);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(41),Time);
        Utf8.GetBytes(Relative,data.AsSpan(49));
        HMACSHA256.HashData(key,data.AsSpan(32),data.AsSpan(0,32));
        return data;
    }
    internal static Node Decode(byte[] data,byte[] key)
    {
        if(data.Length is <50 or >4096 || !CryptographicOperations.FixedTimeEquals(
            HMACSHA256.HashData(key,data.AsSpan(32)),data.AsSpan(0,32)))throw new InvalidDataException();
        var path=Utf8.GetString(data.AsSpan(49));
        if(path.Split('/').Any(x=>!Valid(x)))throw new InvalidDataException();
        return new(path,data[32]==1,BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(33)),BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(41)));
    }
    internal bool Matches(Node actual)=>!Directory && !actual.Directory&&Size==actual.Size &&
        (Time==0||actual.Time==0||Time==actual.Time) && Relative==actual.Relative;
}
internal interface ISource
{
    Task<IReadOnlyList<Node>> List(string relative,CancellationToken token);
    Task Read(Node node,long start,long end,Action<byte[],int> accept,CancellationToken token);
}
internal static class ReadPlan
{
    internal static long End(long start,long length,long size)
    {
        if(start<0 || start>=size || start%4096!=0 || length<=0)throw new InvalidDataException();
        return start+Math.Min(size-start,length);
    }
    internal static async Task Deliver(Stream source,long start,long end,Action<byte[],int> accept,CancellationToken token)
    {
        var block=System.Buffers.ArrayPool<byte>.Shared.Rent(256*1024);
        try
        {
            while(start<end)
            {
                int n=(int)Math.Min(256*1024,end-start);
                await source.ReadExactlyAsync(block.AsMemory(0,n),token);
                token.ThrowIfCancellationRequested();
                accept(block,n);start+=n;
            }
        }
        finally{System.Buffers.ArrayPool<byte>.Shared.Return(block,clearArray:true);}
    }
}
