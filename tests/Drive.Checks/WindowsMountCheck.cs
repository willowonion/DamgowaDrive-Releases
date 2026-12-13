using System.Diagnostics;
using System.Runtime.InteropServices;
using Drive.Core;

internal static class WindowsMountCheck
{
    public static async Task RunAsync(Rclone bin, Profile profile, string masked, string area,
        string folder, Action<bool,string> check)
    {
        var arch = RuntimeInformation.OSArchitecture;
        check(OperatingSystem.IsWindows() && arch == RuntimeInformation.ProcessArchitecture &&
            NativeFiles.Matches(bin.Executable, arch) &&
            NativeFiles.Matches(Path.Combine(AppContext.BaseDirectory, "DamgowaDrive.exe"), arch),
            $"native Windows, app, checks and rclone ({arch})");

        var drives = Environment.GetLogicalDrives();
        char letter = Enumerable.Range('D',23).Select(n => (char)n).Reverse()
            .First(c => !drives.Any(x => x[0] == c));
        var p = profile with { Letter = letter, Name = "DamgowaTest-" + Guid.NewGuid().ToString("N")[..8] };
        var sample = Guid.NewGuid().ToByteArray();
        var nonce = Guid.NewGuid().ToString("N");
        File.WriteAllBytes(Path.Combine(folder,nonce + ".in"),sample);
        string drive = p.Point + "\\";
        string input = Path.Combine(drive,nonce + ".in");
        string output = Path.Combine(drive,nonce + ".out");
        Console.WriteLine($"Testing temporary {drive} with local files in {folder}. Do not copy other files here.");
        using var session = await Control.StartAsync(bin, p, masked, Path.Combine(area, "mount-cache"));
        try
        {
            await session.MountAsync(p);
            for (int i = 0; i < 25 && !File.Exists(input); i++) await Task.Delay(300);
            check(await session.FindPointAsync(p) != null && File.ReadAllBytes(input).SequenceEqual(sample),
                "mounted drive reads the unique server file");
            using var worker = Process.GetProcessById(session.Key.Pid);
            var module = worker.Modules.Cast<ProcessModule>().FirstOrDefault(m =>
                m.ModuleName.Equals(arch == Architecture.Arm64 ? "winfsp-a64.dll" : "winfsp-x64.dll",
                    StringComparison.OrdinalIgnoreCase));
            check(module != null && NativeFiles.Matches(module.FileName, arch),
                "matching WinFsp DLL loaded into rclone");
            var payload = new byte[1_048_577];
            Random.Shared.NextBytes(payload);
            using (var f = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None)) f.Write(payload);
            string dest = Path.Combine(folder,nonce + ".out");
            for (int i = 0; i < 120; i++)
            {
                if ((await session.ReadActivityAsync()).Idle && File.Exists(dest)) break;
                await Task.Delay(500);
            }
            check(File.ReadAllBytes(dest).SequenceEqual(payload), "drive write reached independent server directory");
        }
        finally
        {
            if (!session.Exited && await session.FindPointAsync(p) != null)
                await session.UnmountAsync(p);
            await session.QuitEmptyAsync(p);
        }
        check(!Environment.GetLogicalDrives().Any(d => d[0] == letter), "drive letter released");
    }
}
