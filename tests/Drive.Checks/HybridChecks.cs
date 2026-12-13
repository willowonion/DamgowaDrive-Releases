using Drive.Core;
using System.Diagnostics;
using System.Net;
using System.Text.Json;

internal static class HybridChecks
{
    public static void Run(Profile old, Drive.Core.Activity idle, Action<bool,string> check)
    {
        var saved = JsonSerializer.SerializeToNode(old)!.AsObject();
        saved.Remove("Mode"); saved.Remove("Lan");
        var restored = saved.Deserialize<Profile>()!;
        check(restored.Mode == ConnectionMode.WebDav && restored.Lan == null &&
            restored.Id == old.Id && restored.SameTarget(old), "0.1 profile defaults to WebDAV");
        var net = Guid.NewGuid();
        var lan = new LanBinding("192.168.1.63",net,"0244880022EE","사진");
        var auto = old with { Host="nas.example.com", Port=9802, Folder="/dav/사진/", Https=true,
            Lan=lan, Mode=ConnectionMode.Automatic };
        auto.Validate([]);
        var local = auto with { Mode = ConnectionMode.Smb, Host="", Port=0, Folder="/" };
        local.Validate([]);
        check(lan.Unc == @"\\192.168.1.63\사진" && auto.Point == local.Point &&
            auto.Url == "https://nas.example.com:9802/dav/%EC%82%AC%EC%A7%84/", "one letter and matching share");
        check(JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(auto)) == auto, "hybrid binding round trip");
        check(lan.Matches(net,lan.Mac) && !lan.Matches(Guid.NewGuid(),lan.Mac)
            && !lan.Matches(net,"021122334455"), "both network and hardware must match");
        check(!auto.SameTarget(auto with { Lan = lan with { Ip="192.168.1.65" } }), "new local target requires re-entry");
        void Reject(Action test,string code,string note)
        {
            try { test(); throw new Exception("Unexpected acceptance " + note); }
            catch (DriveException e) { check(e.Code == code, note); }
        }
        foreach (string ip in new[] { "8.8.8.8", "172.32.0.3", "127.0.0.1", "169.254.4.2", "192.168.1.2:445",
            "nas.example.com", "10.4", "::ffff:192.168.1.24", "192.168.01.1" })
            Reject(() => LanBinding.PrivateIp(ip), "PrivateOnly","reject non-LAN or ambiguous address " + ip);
        check(new[]{"172.16.0.1","172.31.0.1","192.168.0.1","10.1.2.3"}.All(x =>
            LanBinding.PrivateIp(x).ToString() == x),"private IPv4 range boundaries");
        bool OnLink(string ip) => LanBinding.OnLink(IPAddress.Parse("192.168.1.33"),24,IPAddress.Parse(ip));
        check(OnLink(lan.Ip) && !OnLink("192.168.1.33") && !OnLink("192.168.2.4")
            && !OnLink("192.168.1.0") && !OnLink("192.168.1.255"),"reject self, off-link, network and broadcast");
        Reject(() => (auto with { Https=false }).Validate([]), "HttpsOnly", "prevent automatic downgrade");
        Reject(() => (auto with { Folder="/other/" }).Validate([]),"ShareMismatch","prevent different folder");
        Reject(() => (auto with { Lan=null }).Validate([]),"PairNeeded","require verified identity");
        Reject(() => (lan with { Mac="FFFFFFFFFFFF" }).Validate(),"PairNeeded","reject invalid device");
        Reject(() => (lan with { Share=@"foo\bar" }).Validate(),"BadShare","reject path in share name");
        Reject(() => (local with { ReadOnly=true }).Validate([]),"SmbReadOnly","no false SMB read-only guarantee");
        check(RoutePolicy.Select(auto,true,false)==Transport.Smb,"automatic prefers trusted SMB");
        check(RoutePolicy.Select(auto,false,false)==Transport.WebDav,"automatic HTTPS fallback");
        check(RoutePolicy.Select(auto,true,true)==Transport.WebDav,"unclean WebDAV session takes priority");
        check(RoutePolicy.Select(auto with {ReadOnly=true},true,false)==Transport.WebDav,"read-only stays on WebDAV");
        check(RoutePolicy.Select(old,true,false)==Transport.WebDav,"legacy WebDAV never selects SMB");
        check(RoutePolicy.Select(local,true,false)==Transport.Smb,"SMB-only selection");
        Reject(() => RoutePolicy.Select(local,false,false),"LanOffline","SMB-only never falls back");
        Reject(() => RoutePolicy.Select(local,true,true),"Pending","unclean cache locks out SMB");
        check(RoutePolicy.CanFallback("SmbConflict") && !RoutePolicy.CanFallback("InUse") &&
            !RoutePolicy.CanFallback("Ownership"),"do not steal conflicting mapping");
        check(RoutePolicy.Plan(Transport.WebDav,Transport.WebDav,idle)==SwitchAction.Keep,"no unnecessary remount");
        check(RoutePolicy.Plan(Transport.WebDav,Transport.Smb,null,true)==SwitchAction.Defer,"unknown transfers block switch");
        check(new[] { idle with { Queued=1 }, idle with { Uploading=1 }, idle with { Transfers=1 },
            idle with { Errors=1 }, idle with { Full=true } }.All(a =>
            RoutePolicy.Plan(Transport.WebDav,Transport.Smb,a,true)==SwitchAction.Defer),"busy cannot be overridden");
        check(RoutePolicy.Plan(Transport.WebDav,Transport.Smb,idle)==SwitchAction.Ask,"ask about open files");
        check(RoutePolicy.Plan(Transport.WebDav,Transport.Smb,idle,true)==SwitchAction.Change,"confirmed idle switch");
        check(RoutePolicy.Plan(Transport.Smb,Transport.WebDav,null)==SwitchAction.Change,"SMB requires native non-force cancellation");
        check(Rclone.Failure("x509: cannot validate certificate for 192.168.1.3 because it doesn't contain any IP SANs")=="TlsName",
            "explain IP SAN mismatch");
        check(Rclone.Failure("x509: certificate is valid for host.example, not other.example")=="TlsName","explain DNS mismatch");
        check(Rclone.Failure("x509: certificate has expired or is not yet valid")=="TlsDate","explain expiration");
        check(Rclone.Failure("x509: certificate signed by unknown authority")=="TlsTrust","explain trust chain");
        check(Rclone.Failure("http: server gave HTTP response to HTTPS client")=="TlsPort","explain wrong protocol");
        check(Rclone.Failure("server:4010: i/o timeout")=="Timeout" && Rclone.Failure("403 Forbidden")=="Auth","separate port and authentication");
    }
}
