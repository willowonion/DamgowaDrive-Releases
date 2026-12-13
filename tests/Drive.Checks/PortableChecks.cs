using Drive.Core;
using System.Text.Json;

internal static class PortableChecks
{
    public static async Task RunAsync(Profile web, Action<bool, string> check)
    {
        var id = Guid.NewGuid();
        var network = Guid.NewGuid();
        NasShare Share(string name, char? letter) => new(Guid.NewGuid(), name, letter);
        var nas = new SmbNas(id, "우리집 NAS", "192.168.0.10", network, "02ADDEBEEF10", "tester", "unique-sample-pass",
            true, true, [Share("Photos",'P'), Share("Videos",'V'), Share("Documents",'D'), Share("Backup",null)]);
        var legacy = JsonSerializer.Serialize(new { Profiles = new[] { web }, Language = "ko",
            Appearance = "Dark", RclonePath = "", ExplorerIcon = false });
        var existing = JsonSerializer.Deserialize<Settings>(legacy)!;
        check(!existing.ExplorerIcon && existing.Servers.Count == 0 && existing.Expand().Single() == web,
            "0.3 profiles preserved without servers");
        var stored = existing.ReplaceServer(null,nas);
        var expanded = stored.Expand();
        check(expanded.Count == 4 && new string(expanded.Select(p=>p.Letter).ToArray()) == "ZPVD", "WebDAV root plus P V D");
        check(expanded[0] == web && web.Mode == ConnectionMode.WebDav && web.Folder == "/", "WebDAV identity untouched");
        check(expanded.Skip(1).All(p => p.NasId == id && p.User == nas.User && p.Password == nas.Password &&
            p.Lan!.Network == network && p.Lan.Mac == nas.Mac && p.Lan.Ip == nas.Ip), "single local identity");
        check(expanded[1].Lan!.Unc == @"\\192.168.0.10\Photos", "SMB UNC");
        check(expanded.Skip(1).All(p => RoutePolicy.Select(p,true,false) == Transport.Smb), "group uses only local SMB");
        check(expanded.Skip(1).All(p => p.AutoConnect && p.AutoReconnect), "group connection settings");
        var text = JsonSerializer.Serialize(stored);
        check(text.Split(nas.Password).Length == 2 && !nas.ToString().Contains(nas.Password), "credential stored once and not displayed");
        var back = JsonSerializer.Deserialize<Settings>(text)!;
        check(back.Expand().SequenceEqual(expanded) && back.Servers.Single().Shares.Count == 4, "group round trip, disabled share retained");
        var changed = nas with { Shares = [nas.Shares[0] with { Letter = null }, nas.Shares[1], nas.Shares[2], nas.Shares[3] with { Letter='B' }] };
        void Reject(SmbNas invalid, string code, string label)
        {
            try { stored.ReplaceServer(id,invalid); }
            catch (DriveException ex) { check(ex.Code == code,label); return; }
            throw new Exception("Accepted invalid group " + label);
        }
        Reject(changed, "BadLetter","reject reserved letter");
        changed = changed with { Shares = [..changed.Shares.Take(3),nas.Shares[3] with { Letter='Y' }] };
        var next = stored.ReplaceServer(id,changed).Expand();
        check(next.Count == 4 && next[3].Name == "Backup" && next[3].Letter == 'Y' && next[1] == expanded[2],
            "change selection without mutating another lease");
        check(stored.ReplaceServer(id,null).Expand().Single() == web,"remove group keeps WebDAV");
        check(stored.ReplaceServer(id,nas with { Shares = nas.Shares.Select(s => s with { Letter = null }).ToList() })
            .Expand().Single() == web, "disable all shares retains NAS only");
        Reject(nas with { Shares = [] }, "NeedShare", "empty list");
        Reject(nas with { Shares = [..nas.Shares,Share("pHOtos",null)] },"DuplicateShare","case insensitive duplicate");
        Reject(nas with { Shares = [..nas.Shares,Share("More",'P')] },"Duplicate","duplicate within NAS");
        Reject(nas with { Shares = [..nas.Shares,Share("More",'Z')] },"Duplicate","collision with WebDAV");
        Reject(nas with { Shares = [Share(@"volume\photos",'Q')] },"BadShare","reject nested share");
        Reject(nas with { Shares = [Share("..",'Q')] },"BadShare","reject traversal");
        Reject(nas with { Shares = [Share("IPC$",'Q')] },"BadShare","reject IPC");
        Reject(nas with { Shares = [new NasShare(web.Id,"backup",null)] },"DuplicateShare","protect ID of another profile");
        Reject(nas with { Ip = "8.8.8.8" },"PrivateOnly","reject nonlocal server");
        Reject(nas with { Network = Guid.Empty },"PairNeeded","require confirmed network");
        Reject(nas with { Mac = "000000000000" },"PairNeeded","require confirmed MAC");
        Reject(nas with { Password = "" },"BadLogin","reject missing secret");
        var other = nas with { Id=Guid.NewGuid(), Name="second", Ip="192.168.0.19", Shares=[Share("Photos",'T')] };
        check(stored.ReplaceServer(null,other).Expand().Last().Letter == 'T', "same share name across two NAS");
        try { stored.ReplaceServer(null,other with { Ip=nas.Ip }); throw new Exception("duplicate NAS"); }
        catch (DriveException ex) { check(ex.Code == "NasExists","one account per IP"); }
        check(stored.Expand().SequenceEqual(expanded),"invalid updates leave current configuration intact");
        check(nas.CanReuse(nas.User,nas.Binding("Videos")) && !nas.CanReuse("other",nas.Binding("Videos")) &&
            !nas.CanReuse(nas.User,nas.Binding("Photos") with { Network = Guid.NewGuid() }) &&
            !nas.CanReuse(nas.User,nas.Binding("Photos") with { Mac = "020000ABCDEF" }) &&
            !nas.CanReuse(nas.User,nas.Binding("Photos") with { Ip = "192.168.0.20" }),"password bound to account and confirmed NAS");
        check(SmbNas.SuggestLetter("Photos",['Z']) == 'P' && SmbNas.SuggestLetter("Videos",['Z','P']) == 'V'
            && SmbNas.SuggestLetter("Documents",['Z','P','V']) == 'D', "photo video document shortcuts");
        check(SmbNas.SuggestLetter("Photos",['P','Z']) == 'Y' && SmbNas.SuggestLetter("사진",['Z']) == 'Y',
            "fallback to free letter");
        check(SmbNas.SuggestLetter("all", Enumerable.Range('D',23).Select(i => (char)i)) == null, "no free letters");
        check(SmbNas.VisibleFolder("가족 사진",0) && !SmbNas.VisibleFolder("ADMIN$",0) &&
            !SmbNas.VisibleFolder("hidden$",0) && !SmbNas.VisibleFolder("print",1) &&
            !SmbNas.VisibleFolder("IPC",3) && !SmbNas.VisibleFolder("Special",0x80000000),
            "only ordinary shared folders offered");
        foreach (string code in new[] { "LanPublic","LanArp","LanSubnet","LanChanged" })
            check(RecoveryPolicy.Transient(code) && RoutePolicy.CanFallback(code), "automatic LAN handling " + code);
        await ExitChecks(check);
    }

    private static async Task ExitChecks(Action<bool,string> check)
    {
        var idle = new Drive.Core.Activity(0,0,0,false,0);
        var pending = idle with { Queued=1 };
        var samples = new Queue<Drive.Core.Activity>([pending,idle,pending,idle,idle]);
        var waits = new List<int>();
        Task Delay(int n) { waits.Add(n); return Task.CompletedTask; }
        await ShutdownPolicy.WaitForIdleAsync(() => Task.FromResult(samples.Dequeue()),Delay);
        check(samples.Count==0 && waits.SequenceEqual(new[] {1000,5500,1000,5500}),"wait for continuous idle despite delayed write");
        waits.Clear();
        await ShutdownPolicy.WaitForIdleAsync(() => Task.FromResult(idle),Delay);
        check(waits.SequenceEqual(new[] {5500}),"ordinary idle shutdown");
        async Task Blocked(Drive.Core.Activity state,string expected,string label)
        {
            waits.Clear();
            try { await ShutdownPolicy.WaitForIdleAsync(() => Task.FromResult(state),Delay); }
            catch (DriveException ex) { check(ex.Code == expected && waits.Sum()<=15000,label); return; }
            throw new Exception("unsafe release");
        }
        await Blocked(pending,"ActiveTransfer","persistent queue blocks normal close");
        await Blocked(idle with { Uploading=1 },"ActiveTransfer","upload blocks normal close");
        await Blocked(idle with { Transfers=1 },"ActiveTransfer","active file blocks normal close");
        await Blocked(idle with { Errors=1 },"CacheError","cache error is not generic busy");
        await Blocked(idle with { Full=true },"CacheError","out of space is not generic busy");
        try { await ShutdownPolicy.WaitForIdleAsync(() => throw new DriveException("UnknownTransfers"),Delay); }
        catch (DriveException e) { check(e.Code=="UnknownTransfers","statistics failure blocks normal close"); }
        var key = new SessionKey(242,123,"C:\\Test\\rclone.exe",1900,"unlogged");
        check(ShutdownPolicy.MayStop(key,key,true,242,123,key.Exe),"match verified worker");
        check(!ShutdownPolicy.MayStop(key,key,false,242,123,key.Exe),"refuse unverified process");
        check(!ShutdownPolicy.MayStop(key,null,true,242,123,key.Exe),"refuse missing marker");
        check(!ShutdownPolicy.MayStop(key,key with { Secret="other" },true,242,123,key.Exe),"refuse replaced session");
        check(!ShutdownPolicy.MayStop(key,key,true,242,124,key.Exe),"refuse reused PID");
        check(!ShutdownPolicy.MayStop(key,key,true,243,123,key.Exe),"refuse wrong process");
        check(!ShutdownPolicy.MayStop(key,key,true,242,123,@"C:\other\rclone.exe"),"refuse other installation");
    }

    public static async Task WorkerAsync(Rclone bin, Profile p, string masked, string area, string folder, Action<bool,string> check)
    {
        string path = Directory.CreateDirectory(Path.Combine(area,"forced-cache")).FullName;
        string marker = Path.Combine(path, "keep.me");
        File.WriteAllText(marker,"intact");
        using var one = await Control.StartAsync(bin,p,masked,path);
        using var two = await Control.StartAsync(bin,p,masked,Path.Combine(area,"other-cache"));
        try
        {
            try { await one.StopOwnedAsync(two.Key); throw new Exception("wrong marker accepted"); }
            catch (DriveException e) { check(e.Code == "Ownership" && !one.Exited && !two.Exited, "cross-session stop refused"); }
            var request = new { type = "webdav", fs = p.Remote + ":", addr = "127.0.0.1:0",
                vfsOpt = JsonSerializer.SerializeToElement(p.MountRequest()).GetProperty("vfsOpt") };
            var serve = await one.CallAsync("serve/start", request);
            byte[] data = new byte[131081];
            Random.Shared.NextBytes(data);
            var remoteFile = "restore-" + Guid.NewGuid().ToString("N") + ".bin";
            string serverPath = Path.Combine(folder,remoteFile);
            using var client = new HttpClient(new HttpClientHandler { UseProxy=false });
            using var result = await client.PutAsync("http://" + serve.GetProperty("addr").GetString() +
                "/" + remoteFile,new ByteArrayContent(data));
            result.EnsureSuccessStatusCode();
            check(!File.Exists(serverPath) && !(await one.ReadActivityAsync()).Idle,"force test begins before deferred upload");
            await one.StopOwnedAsync(one.Key);
            await two.VerifyAsync();
            check(one.Exited && !two.Exited,"force exit touches the selected rclone worker only");
            check(File.ReadAllText(marker)=="intact","force path preserves cache directory");
            check(Control.Restore(one.Key) == null, "exited worker is not reattached");
            bool pending = !File.Exists(serverPath);
            using var recovery = await Control.StartAsync(bin,p,masked,path);
            try
            {
                var restarted = await recovery.CallAsync("serve/start",request);
                for (int n=0;n<80;n++)
                {
                    if (File.Exists(serverPath) && (await recovery.ReadActivityAsync()).Idle) break;
                    await Task.Delay(250);
                }
                check(File.Exists(serverPath) && File.ReadAllBytes(serverPath).SequenceEqual(data),
                    pending ? "queued file replayed byte-for-byte from the retained cache" :
                    "closing worker completed queued file byte-for-byte");
                await recovery.CallAsync("serve/stop",new { id = restarted.GetProperty("id").GetString() });
            }
            finally { await recovery.QuitEmptyAsync(p); }
        }
        finally
        {
            if (!one.Exited) await one.QuitEmptyAsync(p);
            if (!two.Exited) await two.QuitEmptyAsync(p);
        }
    }
}
