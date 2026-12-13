using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace Drive.Core;

public static class NativeFiles
{
    public static bool Matches(string file, Architecture arch)
    {
        if (arch is not (Architecture.Arm64 or Architecture.X64)) return false;
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(stream);
            return pe.PEHeaders.CoffHeader.Machine == (arch == Architecture.Arm64 ? Machine.Arm64 : Machine.Amd64);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
        { return false; }
    }
}

public static class RecoveryPolicy
{
    public static TimeSpan? Backoff(int attempt, bool onBattery)
    {
        int[] seconds = onBattery ? [30, 90, 300] : [5, 15, 45, 120, 300];
        return attempt >= 0 && attempt < seconds.Length ? TimeSpan.FromSeconds(seconds[attempt]) : null;
    }
    public static bool Transient(string? code) =>
        code is "WorkerLost" or "Timeout" or "ServerError" or "LanOffline" or "LanNetwork" or "LanPublic" or "LanChanged" or "LanSubnet" or "LanArp";
}
