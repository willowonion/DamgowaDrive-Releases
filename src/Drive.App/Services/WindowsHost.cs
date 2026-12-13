using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Drive.App.Services;

public sealed record Components(Rclone? Engine, string RcloneVersion, string WinFspVersion, string? Problem = null)
{
    public string? WebDavIssue => WebDavSupport.Problem(Engine!=null,Problem,WinFspVersion);
    public bool Ready => WebDavIssue==null;
}

public static class WindowsHost
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process2(IntPtr handle, out ushort processMachine, out ushort nativeMachine);

    public static Architecture Platform
    {
        get
        {
            try
            {
                using var process = Process.GetCurrentProcess();
                if (IsWow64Process2(process.Handle, out _, out var machine))
                    return machine switch { 0xAA64 => Architecture.Arm64, 0x8664 => Architecture.X64, _ => Architecture.X86 };
            }
            catch (EntryPointNotFoundException) { }
            return RuntimeInformation.OSArchitecture;
        }
    }
    public static void RequireNative()
    {
        if (Platform is not (Architecture.Arm64 or Architecture.X64) || Platform != RuntimeInformation.ProcessArchitecture)
            throw new DriveException("WrongApp");
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDevice(string name, StringBuilder buffer, int length);

    public static bool Assigned(Profile p) => Device(p) != null;
    public static string? Device(Profile p)
    {
        var buffer = new StringBuilder(4096);
        if (QueryDosDevice(p.Point, buffer, buffer.Capacity) != 0) return buffer.ToString();
        return Marshal.GetLastWin32Error() == 2 ? null : throw new DriveException("InUse");
    }

    public static void CheckFree(Profile p)
    {
        using var old = Registry.CurrentUser.OpenSubKey(@"Network\" + p.Letter);
        if (old != null || Assigned(p)) throw new DriveException("InUse");
    }

    public static void OpenDrive(Profile p)
    {
        if (!Assigned(p)) throw new DriveException("MountFailed");
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.Windows), "explorer.exe")) { ArgumentList = { p.Point + "\\" } });
    }

    public static async Task<Components> InspectAsync(string custom)
    {
        var locations = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "rclone.exe"),
            Path.Combine(AppContext.BaseDirectory, "rclone.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "rclone", "rclone.exe")
        };
        string? file = custom.Length > 0 ? custom : locations.FirstOrDefault(File.Exists);
        string fsp = WinFspVersion();
        if (file == null || !Path.IsPathFullyQualified(file) || !File.Exists(file))
            return new(null, "", fsp);
        var platform = Platform;
        if (!NativeFiles.Matches(file, platform)) return new(null, "", fsp, "WrongRclone");
        try
        {
            // Pin the distributed binary. A different installation is an explicit user choice.
            if (file.Equals(locations[0], StringComparison.OrdinalIgnoreCase))
            {
                var expected = platform == Architecture.Arm64
                    ? "1DE2DD43C0345BCB279917AF88FF54BC3A00FE178433D0F490F0348F8CB89028"
                    : "A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7";
                await using var stream = File.OpenRead(file);
                if (Convert.ToHexString(await SHA256.HashDataAsync(stream)) != expected)
                    return new(null, "", fsp, "Integrity");
                return new(new Rclone(file), "1.76.1", fsp);
            }
            // Do not launch an external rclone for a local-only SMB session.
            var version = FileVersionInfo.GetVersionInfo(file).FileVersion;
            return new(new Rclone(file,true),string.IsNullOrWhiteSpace(version) ? Strings.Get("OnUse") : version,fsp);
        }
        catch { return new(null, "", fsp); }
    }

    internal static string WinFspVersion()
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            try
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = machine.OpenSubKey(@"SOFTWARE\WinFsp");
                foreach (var name in new[] { "InstallDir", "SxsDir" })
                    if (key?.GetValue(name) is string dir && Path.IsPathFullyQualified(dir)) dirs.Add(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { /* Still try the other registry view and the standard directories. */ }
        }
        foreach (var pf in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            dirs.Add(Path.Combine(Environment.GetFolderPath(pf), "WinFsp"));
        var file=WebDavSupport.FindPair(dirs,Platform);
        if (file==null) return "";
        try
        {
            var version=FileVersionInfo.GetVersionInfo(file).FileVersion;
            return string.IsNullOrWhiteSpace(version) ? "DLL" : version;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        { return ""; }
    }
}
