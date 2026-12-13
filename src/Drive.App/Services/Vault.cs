using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace Drive.App.Services;

public sealed class Vault : IDisposable
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WillowOnion", "DamgowaDrive");
    private readonly FileStream instance;
    public Settings Data { get; private set; }

    public Vault()
    {
        Secure(Root);
        try { instance = File.Open(Path.Combine(Root, "running.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new DriveException("Already"); }
        Data = Read<Settings>("profiles.bin") ?? new Settings([]);
        Data.Expand();
    }

    private static void Secure(string path)
    {
        var di = Directory.CreateDirectory(path);
        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) throw new DriveException("StorageError");
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        using var user = WindowsIdentity.GetCurrent();
        foreach (var sid in new[] { user.User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(acl);
    }

    public string Cache(Profile p)
    {
        var folder=Path.Combine(Root,"cache");
        Secure(folder);
        var path = Path.Combine(folder,p.Id.ToString("N"));
        Secure(path);
        return path;
    }

    private static T? Read<T>(string name) where T : class
    {
        var file = Path.Combine(Root, name);
        if (!File.Exists(file)) return null;
        byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<T>(plain) ?? throw new DriveException("Locked"); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void Write<T>(string name, T data)
    {
        var file = Path.Combine(Root, name);
        var temp = file + ".new";
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(data);
        try
        {
            byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(encrypted);
                stream.Flush(true);
            }
            File.Move(temp, file, true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Save(Settings settings)
    {
        settings.Expand();
        Write("profiles.bin", settings);
        Data = settings;
    }

    // The record doubles as an unclean-session marker. Only a verified clean stop removes it.
    private static string Key(Profile p) => p.Id.ToString("N") + ".session";
    public bool Outstanding(Profile p) => File.Exists(Path.Combine(Root, Key(p)));
    public SessionKey? LoadSession(Profile p) => Read<SessionKey>(Key(p));
    public void SaveSession(Profile p, SessionKey key) => Write(Key(p), key);
    public void ClearSession(Profile p) => File.Delete(Path.Combine(Root, Key(p)));

    private static string SmbKey(Profile p) => p.Id.ToString("N") + ".smb";
    public SmbLease? LoadSmb(Profile p) => Read<SmbLease>(SmbKey(p));
    public void SaveSmb(Profile p, SmbLease lease) => Write(SmbKey(p), lease);
    public void ClearSmb(Profile p) => File.Delete(Path.Combine(Root, SmbKey(p)));

    public static void Log(string code, Profile? p = null)
    {
        try
        {
            var path = Path.Combine(Root, "events.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                File.Move(path, path + ".1", true);
            File.AppendAllText(path, $"{DateTimeOffset.UtcNow:O} {p?.Point ?? "--"} {code}\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public void Dispose() => instance.Dispose();
}
