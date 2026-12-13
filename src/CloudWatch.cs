namespace Drive.Cloud;

// An explicit, session-only opt-in for exactly one selected folder per NAS.
internal sealed class FolderWatch(string path,string relative)
{
    internal readonly string Path=path, Relative=relative;
    internal string Status {get;private set;}="확인 중…";
    long next;
    internal bool Running {get;private set;}
    readonly CancellationTokenSource stop=new();
    internal void Cancel()=>stop.Cancel();
    internal bool IsDue(long now)=>!stop.IsCancellationRequested&&!Running&&now>=next;
    internal async Task Check(Func<string,CancellationToken,Task<int>> discover)
    {
        if(!IsDue(Environment.TickCount64))return;
        Running=true;
        Status="확인 중…";
        try
        {
            int count=await Task.Run(()=>discover(Path,stop.Token),stop.Token);
            Status=$"{DateTime.Now:HH:mm} 확인  ·  새 항목 {count}개";
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){Status="중지됨";}
        catch(Exception){Status="확인 실패  ·  5분 후 재시도";}
        finally{next=Environment.TickCount64+300_000; Running=false;}
    }
    internal static async Task<int> AddNew(string path,Func<string,string> resolve,ISource remote,CloudRoot provider,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string relative=resolve(path);
        var children=await remote.List(relative,ct);
        var names=Directory.GetFileSystemEntries(path).Select(System.IO.Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh=children.Where(n=>!names.Contains(n.Name)).ToList();
        if(relative!=resolve(path))throw new InvalidDataException();
        ct.ThrowIfCancellationRequested();
        provider.Add(path,fresh);
        return fresh.Count;
    }
}
