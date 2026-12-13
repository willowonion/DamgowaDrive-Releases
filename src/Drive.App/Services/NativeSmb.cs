using System.Runtime.InteropServices;
using System.Text;

namespace Drive.App.Services;

public sealed record SmbLease(string Point, string Unc, string Device);

internal static class NativeSmb
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public uint Scope, Type, DisplayType, Usage;
        public string? Local, Remote, Comment, Provider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint WNetAddConnection2W(ref NetResource resource, string password, string username, uint flags);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint WNetGetConnectionW(string device, StringBuilder remote, ref uint length);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint WNetCancelConnection2W(string name, uint flags, [MarshalAs(UnmanagedType.Bool)] bool force);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint WNetGetProviderNameW(uint type, StringBuilder provider, ref uint length);

    public static Task<SmbLease> ConnectAsync(Profile profile) => Task.Run(() =>
    {
        profile.Validate([]);
        if (!RoutePolicy.MayUseSmb(profile, false)) throw new DriveException("BadMode");
        var lan = profile.Lan!;
        uint capacity = 512;
        var name = new StringBuilder((int)capacity);
        if (WNetGetProviderNameW(0x00020000, name, ref capacity) != 0) throw new DriveException("SmbFailure");
        var resource = new NetResource { Type = 1, Local = profile.Point, Remote = lan.Unc, Provider = name.ToString() };
        LocalNas.VerifyImmediately(lan);
        WindowsHost.CheckFree(profile);
        uint result = WNetAddConnection2W(ref resource, profile.Password, profile.User, 4); // CONNECT_TEMPORARY
        if (result != 0) throw new DriveException(result switch
        {
            85 or 1202 => "InUse", 1219 => "SmbConflict",
            5 or 86 or 1326 or 1327 or 1330 or 1331 or 1909 => "SmbDenied",
            53 or 67 => "SmbShare", 64 or 1222 or 1231 or 1232 => "LanOffline",
            _ => "SmbFailure"
        });
        // A success without verifiable ownership is never followed by another mapping.
        var device = WindowsHost.Device(profile) ?? throw new DriveException("Ownership");
        var lease = new SmbLease(profile.Point,lan.Unc,device);
        if (!Owns(profile,lease)) throw new DriveException("Ownership");
        return lease;
    });

    private static bool Owns(Profile p, SmbLease lease)
    {
        if (p.Point != lease.Point || p.Lan?.Unc != lease.Unc) throw new DriveException("Ownership");
        var first = WindowsHost.Device(p);
        if (first == null) return false;
        if (first != lease.Device) throw new DriveException("Ownership");
        uint n = 2048;
        var remote = new StringBuilder((int)n);
        if (WNetGetConnectionW(p.Point,remote,ref n) != 0 ||
            !string.Equals(remote.ToString().TrimEnd('\\'),lease.Unc,StringComparison.OrdinalIgnoreCase))
            throw new DriveException("Ownership");
        return true;
    }

    public static Task<bool> IsOursAsync(Profile p, SmbLease lease) => Task.Run(() => Owns(p,lease));
    public static Task DisconnectAsync(Profile p, SmbLease lease, bool force = false) => Task.Run(() =>
    {
        if (!Owns(p,lease)) return;
        // Only cancel the verified letter, never a server or another application's connections.
        uint result = WNetCancelConnection2W(p.Point,0,force);
        if (result is 2401 or 2402 or 2404 or 170 or 32) throw new DriveException("SmbBusy");
        if (result != 0 && !(result == 2250 && !WindowsHost.Assigned(p))) throw new DriveException("UnmountFailed");
        for (int i=0; i<10 && WindowsHost.Device(p) == lease.Device; i++) System.Threading.Thread.Sleep(100);
        if (WindowsHost.Device(p) == lease.Device) throw new DriveException("UnmountFailed");
    });
}
