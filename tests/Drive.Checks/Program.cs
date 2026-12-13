using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Drive.Core;

if (args.FirstOrDefault() == "--compare")
{
    Environment.ExitCode = SwitchCheck.Run(args);
    return;
}
bool surface = args.Length == 1 && args[0] == "--surface";
if (surface)
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    args = [Path.Combine(AppContext.BaseDirectory, "tools", "rclone.exe")];
    if (!NativeFiles.Matches(args[0], System.Runtime.InteropServices.RuntimeInformation.OSArchitecture))
        throw new DriveException("WrongRclone");
}
var checks = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new Exception("FAIL: " + label);
    Console.WriteLine("PASS " + label);
    checks++;
}
void Invalid(Profile candidate, string code, params Profile[] others)
{
    try { candidate.Validate(others); }
    catch (DriveException ex) { Check(ex.Code == code, code); return; }
    throw new Exception("Unexpected acceptance: " + code);
}
var p = new Profile(Guid.NewGuid(), "예시 NAS", "127.0.0.1", 8080, false, "/프로젝트 one/",
    "drive-user", "임시_TEST_$#%:@&+! ", 'X', false, false, false, 10, 24);
p.Validate([]);
Check(p.Url == "http://127.0.0.1:8080/%ED%94%84%EB%A1%9C%EC%A0%9D%ED%8A%B8%20one/", "UTF-8 path");
Check((p with { Folder = "/a%#?/" }).Url.EndsWith("/a%25%23%3F/"), "literal path");
Check(!p.ToString().Contains(p.Password), "no password in profile display");
Invalid(p with { Host = "https://host/path" }, "BadHost");
Invalid(p with { Host = "name:pass@host" }, "BadHost");
Invalid(p with { Letter = 'C' }, "BadLetter");
Invalid(p with { Name = "root\\share" }, "BadName");
Invalid(p with { Password = "a\nb" }, "BadLogin");
Invalid(p with { Folder = "/valid/../x" }, "BadPath");
Invalid(p with { Port = 70000 }, "BadHost");
Invalid(p with { AgeHours = -1 }, "BadCache");
Invalid(p with { Id = Guid.NewGuid(), Letter = 'Y' }, "Duplicate", p);
Invalid(p with { Id = Guid.NewGuid(), Name = "Other" }, "Duplicate", p);
Check(!p.SameTarget(p with { User = "someone" }) && !p.SameTarget(p with { Port = 81 }), "cache identity");
var mount = JsonSerializer.SerializeToElement((p with { ReadOnly = true }).MountRequest());
Check(mount.GetProperty("mountOpt").GetProperty("NetworkMode").GetBoolean() &&
    mount.GetProperty("mountOpt").GetProperty("VolumeName").GetString() == @"\\Damgowa\예시 NAS"
    && mount.GetProperty("vfsOpt").GetProperty("CacheMode").GetString()=="writes" &&
    mount.GetProperty("vfsOpt").GetProperty("ReadOnly").GetBoolean() &&
    !mount.ToString().Contains(p.Password), "network mount, volume and read-only options");
var core = JsonSerializer.SerializeToElement(new { });
var vfs = JsonSerializer.SerializeToElement(new { diskCache = new { uploadsQueued = 0,
    uploadsInProgress = 0, outOfSpace = false, erroredFiles = 0 } });
var idle = Drive.Core.Activity.Parse(vfs, core);
Check(idle.Idle && !(idle with { Queued=1 }).Idle && !(idle with { Uploading=1 }).Idle
    && !(idle with { Errors=1 }).Idle && !(idle with { Full=true }).Idle
    && !(idle with { Transfers=1 }).Idle, "block unsafe unmount");
try { Drive.Core.Activity.Parse(core, core); throw new Exception("Missing status"); }
catch (DriveException e) { Check(e.Code == "UnknownTransfers", "fail closed"); }

Check(RecoveryPolicy.Backoff(0,true) > RecoveryPolicy.Backoff(0,false)
    && RecoveryPolicy.Backoff(3,true) == null && RecoveryPolicy.Backoff(5,false) == null,
    "battery-aware backoff stops");
Check(RecoveryPolicy.Transient("WorkerLost") && !RecoveryPolicy.Transient("Auth")
    && !RecoveryPolicy.Transient("Tls") && !RecoveryPolicy.Transient("InUse"), "limit reconnect triggers");
HybridChecks.Run(p, idle, Check);
IconChecks.Run(Check);
var rootProfile = p with { Host = "nas.example.com", Https = true, Port = 9802,
    Folder = "/", Name = "ASUSTOR", Letter = 'Z', AutoConnect = true };
var legacy = JsonSerializer.Serialize(new { Profiles = new[] { rootProfile },
    Language = "ko", Appearance = "Dark", RclonePath = "" });
var settings = JsonSerializer.Deserialize<Settings>(legacy)!;
Check(settings.Profiles.Single() == rootProfile && settings.Language == "ko" && settings.Appearance == "Dark"
    && settings.ExplorerIcon, "0.2 settings and credentials survive with Explorer icon enabled");
Check(JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings with { ExplorerIcon = false })) is
    { ExplorerIcon: false }, "Explorer icon opt-out persists");
var original = settings.Profiles.Single();
await PortableChecks.RunAsync(original, Check);
GroupChecks.Run(original,Check);
await GroupChecks.BatchAsync(Check);
await UnifiedChecks.Run(original,Check);
TrayChecks.Run(Check);
IdleChecks.Run(Check);
await ReleaseChecks.Run(Check);
WebDavSetupChecks.Run(Check);
if (surface) TrayChecks.Inspect(AppContext.BaseDirectory,Check);
original.Validate(settings.Profiles);
Check(original.Point == "Z:" && original.Url == "https://nas.example.com:9802/" &&
    RoutePolicy.Select(original,true,false) == Transport.WebDav &&
    RoutePolicy.Select(original,false,false) == Transport.WebDav,
    "WebDAV root and Z letter retained on either network");
if (args.Length > 1)
{
    foreach (string path in args.Skip(1))
    {
        if (Path.GetFileName(path)=="DamgowaDrive.exe") TrayChecks.Inspect(Path.GetDirectoryName(path)!,Check);
        var arm = path.Contains("arm64",StringComparison.OrdinalIgnoreCase) || path.Contains("a64",StringComparison.OrdinalIgnoreCase);
        var arch = arm ? System.Runtime.InteropServices.Architecture.Arm64 : System.Runtime.InteropServices.Architecture.X64;
        var wrong = arm ? System.Runtime.InteropServices.Architecture.X64 : System.Runtime.InteropServices.Architecture.Arm64;
        if (Path.GetFileName(path)=="DamgowaDrive.exe") WebDavSetupChecks.CheckPair(path,arch,Check);
        Check(NativeFiles.Matches(path, arch) && !NativeFiles.Matches(path, wrong), $"native {arch} {Path.GetFileName(path)}");
    }
}
if (args.Length != 0)
{
    var bin = new Rclone(args[0]);
    Console.WriteLine("rclone " + await bin.VersionAsync());
    var area = Directory.CreateTempSubdirectory("dg-check-").FullName;
    var root = Directory.CreateDirectory(Path.Combine(area, "test-dav")).FullName;
    var folder = Directory.CreateDirectory(Path.Combine(root, "프로젝트 one")).FullName;
    GroupChecks.Seed(root);
    int port;
    using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
    p = p with { Port = port, Password = Guid.NewGuid().ToString("N") + p.Password };
    var si = bin.Command("serve", "webdav", root, "--addr", "127.0.0.1:" + port);
    si.Environment["RCLONE_USER"] = p.User;
    si.Environment["RCLONE_PASS"] = p.Password;
    using var dav = Process.Start(si)!;
    dav.BeginOutputReadLine();
    dav.BeginErrorReadLine();
    try
    {
        for (var i = 0; i < 60; i++)
        {
            try { using var tcp = new TcpClient(); await tcp.ConnectAsync(IPAddress.Loopback, port); break; }
            catch (SocketException) { await Task.Delay(100); }
        }
        if (!surface)
        {
            // A throwaway server certificate must fail normal trust validation.
            using var key = RSA.Create(2048);
            var req = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(san.Build());
            using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddMinutes(-1),DateTimeOffset.Now.AddHours(1));
            string pem = Path.Combine(area, "cert.pem"), secret = Path.Combine(area, "key.pem");
            File.WriteAllText(pem,cert.ExportCertificatePem());
            File.WriteAllText(secret,key.ExportPkcs8PrivateKeyPem());
            int securePort;
            using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); securePort = ((IPEndPoint)l.LocalEndpoint).Port; }
            var secure = bin.Command("serve", "webdav", root, "--addr", "127.0.0.1:" + securePort, "--cert", pem, "--key", secret);
            using var tls = Process.Start(secure)!;
            tls.BeginOutputReadLine();
            tls.BeginErrorReadLine();
            try
            {
                for (var i = 0; i < 60; i++)
                {
                    try { using var tcp = new TcpClient(); await tcp.ConnectAsync(IPAddress.Loopback, securePort); break; }
                    catch (SocketException) { await Task.Delay(100); }
                }
                try { await bin.TestAsync(p with { Https = true, Port = securePort }); throw new Exception("Untrusted TLS accepted"); }
                catch (DriveException ex) { Check(ex.Code == "TlsTrust", "reject untrusted TLS certificate " + ex.Code); }
            }
            finally { if (!tls.HasExited) tls.Kill(); await tls.WaitForExitAsync(); }
        }
        try { await bin.TestAsync(p with { Password = "wrong" }); throw new Exception("Accepted wrong password"); }
        catch (DriveException ex) { Check(ex.Code == "Auth", "reject wrong password " + ex.Code); }
        string masked = await bin.TestAsync(p);
        await GroupChecks.ListAsync(bin,p,Check);
        Check(masked.Length > 0 && masked != p.Password, "real WebDAV listing with Unicode password");
        var info = bin.Command("lsf", p.Remote + ":");
        Rclone.Configure(info, p, masked);
        Check(!info.ArgumentList.Any(a => a.Contains(masked) || a.Contains(p.Password)) &&
              !info.Environment.Values.Contains(p.Password), "credential isolation");
        using var rc = await Control.StartAsync(bin, p, masked, Path.Combine(area, "cache"));
        try
        {
            using var second = Control.Restore(rc.Key) ?? throw new Exception("Orphan");
            await second.VerifyAsync();
            var main=(await rc.CallAsync("options/get")).GetProperty("main");
            int expected=Control.BufferMiB(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);
            var readBuffer=main.GetProperty("BufferSize");
            Check(readBuffer.ToString()==(expected<<20).ToString() || readBuffer.ToString()==expected+"Mi",
                "running WebDAV worker accepted the selected read buffer");
            var active=rc.Memory();
            var restored=second.Memory();
            Check(active.Pid==rc.Key.Pid && active.WorkingSet>0 && restored.Pid==active.Pid &&
                RamSnapshot.Sum(ProcessRam.Read(Process.GetCurrentProcess()),[active,restored]).Workers==1,
                "live rclone and reattached handle count once in RAM snapshot");
            Check(await second.FindPointAsync(p) == null, "authenticated daemon and PID recovery");
            Check(await rc.ProbeAsync(p), "recovery probe checks WebDAV root");
            var data = new byte[131073];
            Random.Shared.NextBytes(data);
            File.WriteAllBytes(Path.Combine(area, "sample.bin"), data);
            await rc.CallAsync("operations/copyfile", new { srcFs = area, srcRemote = "sample.bin",
                dstFs = p.Remote + ":", dstRemote = "업로드 test.bin" });
            Check(File.ReadAllBytes(Path.Combine(folder,"업로드 test.bin")).SequenceEqual(data), "real WebDAV PUT");
            await rc.CallAsync("operations/copyfile", new { srcFs = p.Remote + ":", srcRemote = "업로드 test.bin",
                dstFs = area, dstRemote = "returned.bin" });
            Check(File.ReadAllBytes(Path.Combine(area, "returned.bin")).SequenceEqual(data), "real WebDAV GET, byte equality");
            // Exercise VFS statistics without a Windows driver on the CI host.
            var serve = await rc.CallAsync("serve/start", new { type = "webdav", fs = p.Remote + ":",
                addr = "127.0.0.1:0",
                vfsOpt = JsonSerializer.SerializeToElement(p.MountRequest()).GetProperty("vfsOpt") });
            var stats = await rc.ReadActivityAsync();
            Check(stats.Idle, "real VFS idle snapshot");
            var opts = (await rc.CallAsync("vfs/stats")).GetProperty("opt");
            Check(opts.GetProperty("CacheMode").GetInt32() == 2
                && opts.GetProperty("CacheMaxSize").GetInt64() == 10L << 30
                && opts.GetProperty("CacheMaxAge").GetInt64() == 24 * 3600_000_000_000L
                && opts.GetProperty("FilePerms").GetInt32() == 384, "VFS accepts app cache parameters");
            using var c = new HttpClient(new HttpClientHandler { UseProxy = false });
            string address = "http://" + serve.GetProperty("addr").GetString() + "/pending.bin";
            using var response = await c.PutAsync(address, new ByteArrayContent(data));
            response.EnsureSuccessStatusCode();
            Check(!(await rc.ReadActivityAsync()).Idle && !File.Exists(Path.Combine(folder, "pending.bin")),
                "VFS locally accepted a file that is not on NAS yet");
            // Even a collection while a write is queued must not affect the existing mount worker.
            var pid=rc.Key.Pid;
            GC.Collect(GC.MaxGeneration,GCCollectionMode.Aggressive,blocking:true,compacting:true);
            await rc.VerifyAsync();
            Check(pid==rc.Key.Pid && !rc.Exited,"same WebDAV process retained across managed cleanup");
            for (int i = 0; i < 80 && !(await rc.ReadActivityAsync()).Idle; i++) await Task.Delay(250);
            Check((await rc.ReadActivityAsync()).Idle && File.ReadAllBytes(Path.Combine(folder, "pending.bin")).SequenceEqual(data),
                "VFS deferred write completed byte-for-byte");
            await rc.CallAsync("serve/stop", new { id = serve.GetProperty("id").GetString() });
            var ro = await rc.CallAsync("serve/start", new { type = "webdav", fs = p.Remote + ":",
                addr = "127.0.0.1:0", vfsOpt = mount.GetProperty("vfsOpt") });
            var readOnlyAddr = "http://" + ro.GetProperty("addr").GetString() + "/";
            Check((await c.GetByteArrayAsync(readOnlyAddr + "pending.bin")).SequenceEqual(data), "VFS read-only GET");
            using var denied = await c.PutAsync(readOnlyAddr + "denied.bin",new ByteArrayContent(data));
            Check(!denied.IsSuccessStatusCode && !File.Exists(Path.Combine(folder,"denied.bin")), "VFS read-only rejects PUT");
            await rc.CallAsync("serve/stop", new { id = ro.GetProperty("id").GetString() });
        }
        finally { await rc.QuitEmptyAsync(p); }
        Check(rc.Exited, "orderly rcd shutdown");
        await PortableChecks.WorkerAsync(bin,p,masked,area,folder,Check);
        if (surface) await WindowsMountCheck.RunAsync(bin, p, masked, area, folder, Check);
    }
    finally
    {
        if (!dav.HasExited) dav.Kill();
        await dav.WaitForExitAsync();
        if (!surface) Directory.Delete(area, true);
        else Console.WriteLine($"Temporary test data retained in {area}");
    }
}
Console.WriteLine($"{checks} checks passed.");
