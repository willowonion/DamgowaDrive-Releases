using Drive.Core;
using System.Text.Json;

internal static class GroupChecks
{
    private static SmbNas Sample()
    {
        var group = new SmbNas(Guid.NewGuid(),"우리집 NAS","192.168.0.10",Guid.NewGuid(),"02AABBCCDDEE",
            "tester","throwaway-DG-GROUP",true,true,[
                new(Guid.NewGuid(),"Photos",'P'),new(Guid.NewGuid(),"Videos",'V'),
                new(Guid.NewGuid(),"Documents",'D'),new(Guid.NewGuid(),"Backup",null),
                new(Guid.NewGuid(),"가족 사진",'F')],GroupDav.Create("nas.example.org",9802,"/dav"));
        return group;
    }

    public static void Run(Profile old,Action<bool,string> check)
    {
        var nas = Sample();
        var root = nas.WebDav!;
        var settings = new Settings([old]).ReplaceServer(null,nas);
        var active = settings.Expand();
        var group = active.Skip(1).ToList();
        check(active.First() == old && active.Count == 5 && new string(group.Select(p=>p.Letter).ToArray())=="PVDF",
            "hybrid group preserves standalone root and excludes unchecked rows");
        check(group.All(p => p.Mode == ConnectionMode.Automatic && p.Https && p.Host==root.Host && p.Port==9802),
            "all grouped drives have one common HTTPS origin");
        check(group.All(p => p.Lan!.Unc == @"\\192.168.0.10\" + p.Name && p.Folder == "/dav/" + p.Name + "/"),
            "SMB share and WebDAV child correspond exactly");
        check(group.All(p => RoutePolicy.Select(p,true,false)==Transport.Smb &&
            RoutePolicy.Select(p,false,false)==Transport.WebDav &&
            RoutePolicy.Select(p,true,true)==Transport.WebDav), "trusted LAN, away, then pending DAV recovery");
        check(group.All(p=> JsonSerializer.SerializeToElement(p.MountRequest()).GetProperty("mountPoint").GetString()
            == p.Point),"identical drive letters on both transports");
        check(group.Select(p=>p.Remote).Distinct().Count()==group.Count, "one DAV remote per selected share");
        check(group[0].Url=="https://nas.example.org:9802/dav/Photos/" &&
              group[3].Url=="https://nas.example.org:9802/dav/%EA%B0%80%EC%A1%B1%20%EC%82%AC%EC%A7%84/", "UTF-8 collection names");
        check(GroupDav.Create("nas.example.org",443,"/").Folder("Photos")=="/Photos/" &&
            GroupDav.Create("nas.example.org",443,"").Folder("Videos")=="/Videos/","root expands into separate child collections");
        check(GroupDav.ParentOf("/dav/Photos/","Photos")=="/dav/" && GroupDav.ParentOf("/Photos","Photos")=="/" &&
            GroupDav.ParentOf("/dav/","Photos")=="/dav/" && GroupDav.ParentOf("/","")=="/", "reuse parent from editor without doubling a leaf");
        check(nas.Shares.All(x => x.Letter == null || x.Name!="Backup"),"disabled rows have no allocated drive");
        string json = JsonSerializer.Serialize(settings);
        var parsed = JsonSerializer.Deserialize<Settings>(json)!;
        check(json.Split(nas.Password).Length==2 && json.Split(root.Host).Length==2 && parsed.Expand().SequenceEqual(active),
            "group password and endpoint stored once and round trip");
        var v04 = nas with { WebDav=null };
        string legacy = JsonSerializer.Serialize(new Settings([old],SmbServers:[v04])).Replace(",\"WebDav\":null","");
        check(JsonSerializer.Deserialize<Settings>(legacy)!.Expand().Skip(1).All(p=>p.Mode==ConnectionMode.Smb),
            "legacy SMB stays local when an endpoint was never registered");
        var binding = nas.Binding("Videos");
        check(nas.CanReuse(nas.User,binding,root) && !nas.CanReuse(nas.User,binding,root with { Host="other.example.org" })
            && !nas.CanReuse(nas.User,binding,root with { Port=443 }) && !v04.CanReuse(nas.User,binding,root),
            "saved credential never moves to a newly entered DAV server");
        var renamed = (nas with { Name="NAS 1", Password="new value" }).IsolateChangedTargets(nas);
        check(renamed.Shares.SequenceEqual(nas.Shares),"unchanged targets keep IDs after a name or password change");
        var moved = (nas with { WebDav=root with { Root="/new/" }}).IsolateChangedTargets(nas);
        check(!moved.Shares.Any(x=>nas.Shares.Any(y=>y.Id==x.Id)), "root change isolates all cache IDs including unchecked rows");
        check(!v04.IsolateChangedTargets(nas).Shares.Any(x=>nas.Shares.Any(y=>y.Id==x.Id)),"switch to local only detaches prior cache identity");
        var second = group[0] with { NasId=Guid.NewGuid(), Id=Guid.NewGuid(), Letter='Q' };
        check(second.VolumeLabel!=group[0].VolumeLabel,"same share name at two servers keeps distinct DAV volume labels");
        check(group.All(p=>RoutePolicy.SameSwitchGroup(group[0],p)) && !RoutePolicy.SameSwitchGroup(group[0],old)
            && !RoutePolicy.SameSwitchGroup(group[0],second),"one switch approval per NAS only");
        check(!RoutePolicy.SameSwitchGroup(group[0],group[2] with { User="another" }) &&
            !RoutePolicy.SameSwitchGroup(group[0],group[2] with { Lan=group[2].Lan! with { Network=Guid.NewGuid() }}),
            "switch approval cannot extend to a different identity");
        void Reject(Action run, string code, string description)
        {
            try { run(); } catch (DriveException e) { check(e.Code==code,description); return; }
            throw new Exception("Invalid: "+description);
        }
        Reject(()=>GroupDav.Create("https://other.example.org",443,"/"),"BadHost","separate scheme and host");
        Reject(()=>GroupDav.Create("nas.example.org",0,"/"),"BadHost","reject invalid port");
        Reject(()=>GroupDav.Create("nas.example.org",443,"/bad//"),"BadPath","reject empty path segments");
        Reject(()=>GroupDav.Create("nas.example.org",443,"/bad/../more"),"BadPath","reject parent path");
        Reject(()=>GroupDav.Create("nas.example.org",443,"relative"),"BadPath","require absolute collection");
        Reject(()=>root.Folder("photos/album"),"BadShare","prohibit unexpected nested paths");
        Reject(()=> (group[0] with { Folder="/dav/photos/" }).Validate([]),"ShareMismatch","case mismatches are blocked");
        Reject(()=> (group[0] with { Https=false }).Validate([]),"HttpsOnly","never allow automatic downgrade");
        Reject(()=>GroupDav.ReadDirectories("[{}"),"BrowseFailed","reject truncated folder list");
        var names=GroupDav.ReadDirectories("""[{"IsDir":true,"Name":"Photos"},{"IsDir":true,"Name":"Photos"},{"IsDir":false,"Name":"file"},{"IsDir":true,"Name":"ADMIN$"},{"IsDir":true,"Name":"bad/other"},{"IsDir":true,"Name":"child","Path":"parent/child"}]""");
        check(names.SequenceEqual(["Photos"]), "only ordinary unique top-level folders are offered");
    }

    public static async Task BatchAsync(Action<bool,string> check)
    {
        using var gate = new SwitchBatch();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int waiting = 0, inProgress = 0, max = 0, done = 0;
        async Task OneAsync()
        {
            await ShutdownPolicy.WaitForIdleAsync(() => Task.FromResult(new Drive.Core.Activity(0,0,0,false,0)), async _ =>
            {
                if (Interlocked.Increment(ref waiting) == 2) both.TrySetResult();
                await both.Task.WaitAsync(TimeSpan.FromSeconds(3));
            });
            await gate.EnterAsync();
            max = Math.Max(max, Interlocked.Increment(ref inProgress));
            await Task.Yield();
            Interlocked.Decrement(ref inProgress);
            Interlocked.Increment(ref done);
            gate.Leave(false);
        }
        await Task.WhenAll(OneAsync(), OneAsync());
        check(waiting==2 && max==1 && done==2, "parallel idle checks, one remount at a time");
        await gate.EnterAsync();
        var pending=gate.EnterAsync();
        check(!pending.IsCompleted, "later drive keeps its mount during the first switch");
        gate.Leave(true);
        try { await pending; throw new Exception("unexpected extra login"); }
        catch (DriveException e) { check(e.Code=="BatchSkipped","failed login cancels waiting switches before detaching"); }
    }

    public static void Seed(string directory)
    {
        var nas=Sample();
        var parent = Directory.CreateDirectory(Path.Combine(directory,"dav")).FullName;
        foreach (var share in nas.Shares)
        {
            var local = Directory.CreateDirectory(Path.Combine(parent,share.Name)).FullName;
            Directory.CreateDirectory(Path.Combine(local,"여행"));
            File.WriteAllText(Path.Combine(local,"test.txt"),share.Name);
        }
        File.WriteAllText(Path.Combine(parent,"not-a-directory.txt"),"file");
    }

    public static async Task ListAsync(Rclone rclone,Profile loopback,Action<bool,string> check)
    {
        var nas=Sample();
        var dav=nas.WebDav!;
        var found=await rclone.BrowseAsync(loopback with { Folder=dav.Root });
        check(found.ToHashSet().SetEquals(nas.Shares.Select(s=>s.Name)), "live DAV listing returns all direct Unicode folders and excludes files");
        foreach (var share in nas.Shares.Where(s=>s.Letter.HasValue))
        {
            var route=nas.ProfileFor(share);
            var child=loopback with { Id=route.Id, Letter=route.Letter, Folder=route.Folder };
            var list=await rclone.BrowseAsync(child);
            check(list.SequenceEqual(["여행"]), "same child folder visible under "+route.Point);
        }
        try { await rclone.TestAsync(loopback with { Folder="/dav/Missing/" }); throw new Exception("fallback to root"); }
        catch (DriveException e) { check(e.Code=="NoFolder","missing child reports missing folder without mounting the parent"); }
    }
}
