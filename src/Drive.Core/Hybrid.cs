using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;

namespace Drive.Core;

// Value zero also covers profiles written by v0.1.
public enum ConnectionMode { WebDav, Automatic, Smb }
public enum Transport { WebDav, Smb }
public enum SwitchAction { Keep, Defer, Ask, Change }

public sealed record LanBinding(string Ip, Guid Network, string Mac, string Share)
{
    [JsonIgnore] public string Unc => $@"\\{Ip}\{Share}";
    public override string ToString() => "LAN";
    public static IPAddress PrivateIp(string value)
    {
        if (!IPAddress.TryParse(value, out var addr) || addr.AddressFamily != AddressFamily.InterNetwork
            || addr.ToString() != value) throw new DriveException("PrivateOnly");
        var b = addr.GetAddressBytes();
        if (b[0] != 10 && !(b[0] == 172 && b[1] is >= 16 and <= 31) && !(b[0] == 192 && b[1] == 168))
            throw new DriveException("PrivateOnly");
        return addr;
    }

    public static bool OnLink(IPAddress local, int prefix, IPAddress target)
    {
        if (prefix is < 1 or > 30 || local.AddressFamily != AddressFamily.InterNetwork ||
            target.AddressFamily != AddressFamily.InterNetwork || local.Equals(target)) return false;
        uint mask = uint.MaxValue << (32 - prefix);
        static uint Bits(IPAddress ip) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
        var remote = Bits(target);
        return (Bits(local) & mask) == (remote & mask) && (remote & ~mask) != 0 && (remote & ~mask) != ~mask;
    }

    public void Validate()
    {
        PrivateIp(Ip);
        if (Network == Guid.Empty || Mac.Length != 12 || !Mac.All(Uri.IsHexDigit)
            || (Convert.ToByte(Mac[..2],16) & 1) != 0 || Mac == "000000000000")
            throw new DriveException("PairNeeded");
        ValidateShare(Share);
    }

    public static void ValidateShare(string name)
    {
        if (name.Length is 0 or > 80 || name.Trim() != name || name.EndsWith('.') ||
            name.Any(char.IsControl) || name.IndexOfAny("\\/:*?\"<>|@".ToCharArray()) >= 0
            || name.Equals("IPC$", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ADMIN$", StringComparison.OrdinalIgnoreCase))
            throw new DriveException("BadShare");
    }

    public bool Matches(Guid network, string mac) => Network == network &&
        string.Equals(Mac, mac, StringComparison.OrdinalIgnoreCase);
}

public static class RoutePolicy
{
    public static bool SameSwitchGroup(Profile selected, Profile other) =>
        selected.Mode == ConnectionMode.Automatic && other.Mode == ConnectionMode.Automatic &&
        (selected.Id == other.Id || (selected.NasId != null && selected.NasId == other.NasId &&
        selected.Lan != null && other.Lan != null && selected.Lan.Ip == other.Lan.Ip &&
        selected.Lan.Matches(other.Lan.Network, other.Lan.Mac) && selected.User == other.User));

    public static bool MayUseSmb(Profile p, bool outstandingDav) =>
        p.Mode != ConnectionMode.WebDav && !p.ReadOnly && !outstandingDav && p.Lan != null;

    public static Transport Select(Profile p, bool localVerified, bool outstandingDav)
    {
        if (localVerified && MayUseSmb(p, outstandingDav)) return Transport.Smb;
        if (p.Mode == ConnectionMode.Smb) throw new DriveException(outstandingDav ? "Pending" : "LanOffline");
        if (p.Mode == ConnectionMode.Automatic && !p.Https) throw new DriveException("HttpsOnly");
        return Transport.WebDav;
    }

    public static SwitchAction Plan(Transport active, Transport target, Activity? state,
        bool confirmed = false)
    {
        if (active == target) return SwitchAction.Keep;
        // The Windows redirector must still accept a non-forced cancellation.
        if (active == Transport.Smb) return SwitchAction.Change;
        if (state is not { Idle: true }) return SwitchAction.Defer;
        // vfs/stats has no authoritative open-file count. Never silently discard open handles.
        return confirmed ? SwitchAction.Change : SwitchAction.Ask;
    }
    public static bool CanFallback(string code) => code is "LanOffline" or "LanIdentity"
        or "LanNetwork" or "LanPublic" or "LanChanged" or "LanSubnet" or "LanArp" or "SmbDenied" or "SmbConflict" or "SmbFailure" or "SmbShare";
}
