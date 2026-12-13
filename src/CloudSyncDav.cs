using System.Net;
using System.Net.Http.Headers;

namespace Drive.Cloud;

// All mutations go to the registered HTTPS WebDAV origin even when reads use SMB.
// Keep transfers sequential and bound memory to the streaming buffers.
internal sealed class SyncDav : IDisposable
{
    readonly Account account;
    readonly HttpClient http;
    internal SyncDav(Account a,HttpMessageHandler? test=null)
    {
        account=a;
        if(test==null||!new Uri(a.Dav).IsLoopback)Account.Url(a.Dav);
        http=new HttpClient(test??new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false,
            ConnectTimeout=TimeSpan.FromSeconds(10),PooledConnectionLifetime=TimeSpan.FromMinutes(3)})
            {Timeout=TimeSpan.FromHours(6)};
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(a.User+":"+a.Password)));
    }
    bool verifiedConditionalPut;
    internal sealed record Version(string? Tag,long Size,long Time);
    internal sealed record Result(string Path,Version Remote,bool Conflict);
    Uri Target(string path)
    {
        var p=path.Split('/');
        if(p.Length<2||p.Any(x=>!Node.Valid(x))||!account.Folders.Contains(p[0],StringComparer.Ordinal))
            throw new InvalidDataException();
        return new Uri(account.Dav+Node.Escaped(path));
    }
    static Version Inspect(HttpResponseMessage r)
    {
        var t=r.Headers.ETag;
        return new(t is {IsWeak:false}&&t.Tag!="*"?t.Tag:null,r.Content.Headers.ContentLength??-1,
            r.Content.Headers.LastModified?.ToUnixTimeSeconds()??0);
    }
    internal async Task<Version?> Head(string path,CancellationToken token)
    {
        using var time=CancellationTokenSource.CreateLinkedTokenSource(token);
        time.CancelAfter(TimeSpan.FromSeconds(18));
        using var req=new HttpRequestMessage(HttpMethod.Head,Target(path));
        using var r=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,time.Token);
        if(r.StatusCode==HttpStatusCode.NotFound)return null;
        r.EnsureSuccessStatusCode();
        return Inspect(r);
    }
    async Task<(string Digest,Version Remote)> Compare(string path,CancellationToken token)
    {
        using var r=await http.GetAsync(Target(path),HttpCompletionOption.ResponseHeadersRead,token);
        r.EnsureSuccessStatusCode();
        await using var content=await r.Content.ReadAsStreamAsync(token);
        return (Convert.ToHexString(await SHA256.HashDataAsync(content,token)),Inspect(r));
    }
    // A response can be lost after a successful PUT. Compare before retrying instead
    // of manufacturing another copy or guessing that the first write failed.
    internal async Task<Result> Send(string path,Stream file,string hash,string? previousHash,string? tag,
        string? priorAttempt,string alternate,CancellationToken ct)
    {
        var current=await Head(path,ct);
        bool create=current==null&&previousHash==null&&tag==null;
        bool replace=tag!=null&&current?.Tag==tag;
        if(current!=null&&!replace&&(current.Size==file.Length||previousHash!=null||priorAttempt!=null))
        {
            var existing=await Compare(path,ct);
            current=existing.Remote;
            if(existing.Digest==hash)return new(path,current,false);
            replace=current.Tag!=null&&(existing.Digest==previousHash||existing.Digest==priorAttempt);
        }
        // Some WebDAV servers ignore If-Match on PUT, even though GET has an ETag.
        // Test the same method against the unused, unique conflict name first.
        // A server ignoring the impossible tag creates the intended PC copy
        // instead of touching anyone's original. Never delete that copy.
        if(replace&&!verifiedConditionalPut)
        {
            if(await Head(alternate,ct)!=null)replace=false;
            else
            {
                string impossible="\"dg-"+Guid.NewGuid().ToString("N")+"\"";
                var probe=await Put(alternate,file,impossible,ct);
                if(probe!=null)return new(alternate,probe,true);
                verifiedConditionalPut=true;
            }
        }
        if(create||replace)
        {
            var result=await Put(path,file,replace?current!.Tag:null,ct);
            if(result!=null)return new(path,result,false);
        }
        // The remote changed, disappeared, lacks a strong validator, or rejected
        // the precondition. Never retry an unconditional overwrite.
        var other=await Head(alternate,ct);
        if(other!=null)
        {
            var saved=await Compare(alternate,ct);
            if(saved.Digest==hash)return new(alternate,saved.Remote,true);
            throw new CloudError("충돌 사본의 이름이 겹칩니다. PC 파일의 이름을 바꿔 주세요.");
        }
        var copy=await Put(alternate,file,null,ct);
        return new(alternate,copy??throw new CloudError("충돌 사본을 확인하세요."),true);
    }
    async Task<Version?> Put(string path,Stream file,string? tag,CancellationToken ct)
    {
        file.Position=0;
        using var req=new HttpRequestMessage(HttpMethod.Put,Target(path));
        if(tag==null)req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        else
        {
            req.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(tag));
            if(tag.StartsWith("\"dg-",StringComparison.Ordinal))req.Headers.ExpectContinue=true;
        }
        req.Content=new Body(file);
        using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        if(response.StatusCode==HttpStatusCode.PreconditionFailed)return null;
        response.EnsureSuccessStatusCode();
        if(response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.NoContent)
            ||file.Position!=file.Length)throw new IOException("PUT");
        var sent=Inspect(response);
        // Do not trust an unrelated HEAD as the next write's validator. A missing
        // PUT validator is recovered by comparing bytes on the next edit.
        return new(sent.Tag,file.Length,sent.Time);
    }
    sealed class Body(Stream source):HttpContent
    {
        protected override bool TryComputeLength(out long length){length=source.Length;return true;}
        protected override Task SerializeToStreamAsync(Stream s,TransportContext? context)=>source.CopyToAsync(s);
        protected override Task SerializeToStreamAsync(Stream s,TransportContext? context,CancellationToken token)=>
            source.CopyToAsync(s,131072,token);
    }
    public void Dispose()=>http.Dispose();
}
