using System.Net;
using System.Net.Http.Headers;

namespace Drive.Cloud;

// Stream a single, deliberately named copy. No overwrite retries, MOVE or DELETE.
internal static class CloudUpload
{
    internal static string CopyName(string file)
    {
        string name=Path.GetFileNameWithoutExtension(file)+" (Drive "+Guid.NewGuid().ToString("N")[..12]+")"+Path.GetExtension(file);
        if(!Node.Valid(name))throw new CloudError("파일명을 짧게 바꾼 다음 다시 시도해 주세요.");
        return name;
    }
    internal static async Task<string> Put(Account account,string parent,string file,Action<int> report,
        CancellationToken ct,bool loopbackTest=false)
    {
        if(!loopbackTest||!new Uri(account.Dav).IsLoopback)Account.Url(account.Dav);
        if(!account.Folders.Contains(parent.Split('/')[0],StringComparer.Ordinal)||
            parent.Split('/').Any(x=>!Node.Valid(x)))throw new CloudError("등록한 공유의 하위 폴더를 선택하세요.");
        string name=CopyName(file);
        var url=new Uri(account.Dav+Node.Escaped(Node.Child(parent,name)));
        using var client=new HttpClient(new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false,
            ConnectTimeout=TimeSpan.FromSeconds(12)}){Timeout=TimeSpan.FromHours(6)};
        using var req=new HttpRequestMessage(HttpMethod.Put,url);
        req.Headers.Authorization=new AuthenticationHeaderValue("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes(account.User+":"+account.Password)));
        req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        await using var source=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        req.Content=new FileBody(source,report,ct);
        using var result=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!result.IsSuccessStatusCode)throw new CloudError($"업로드를 마치지 못했어요. (HTTP {(int)result.StatusCode})");
        return name;
    }
    sealed class FileBody(FileStream source,Action<int> report,CancellationToken operation):HttpContent
    {
        protected override bool TryComputeLength(out long length){length=source.Length;return true;}
        protected override Task SerializeToStreamAsync(Stream dest,TransportContext? context)=>
            SerializeToStreamAsync(dest,context,operation);
        protected override async Task SerializeToStreamAsync(Stream dest,TransportContext? context,CancellationToken ct)
        {
            var buffer=new byte[131072];
            int last=-1;
            while(true)
            {
                int count=await source.ReadAsync(buffer.AsMemory(),ct);
                if(count==0)break;
                await dest.WriteAsync(buffer.AsMemory(0,count),ct);
                int percent=(int)(source.Position*100d/Math.Max(1,source.Length));
                if(percent!=last){report(percent);last=percent;}
            }
            if(source.Position!=source.Length)throw new EndOfStreamException();
            if(last<0)report(100);
        }
    }
}
