namespace Drive.Core;

public static class ShutdownPolicy
{
    // Require an uninterrupted quiet interval longer than rclone's 5-second write-back.
    // Bounded retries let a transfer which has just closed complete without a second click.
    public static async Task WaitForIdleAsync(Func<Task<Activity>> read, Func<int, Task> delay,
        Action<Activity>? report = null)
    {
        int remaining = 15000;
        bool quiet = false;
        while (true)
        {
            var sample = await read();
            report?.Invoke(sample);
            if (sample.Full || sample.Errors != 0) throw new DriveException("CacheError");
            if (quiet && sample.Idle) return;
            quiet = sample.Idle;
            int ms = quiet ? 5500 : 1000;
            if (remaining < ms) throw new DriveException(quiet ? "WaitAgain" : "ActiveTransfer");
            remaining -= ms;
            await delay(ms);
        }
    }
    public static async Task FinalCheckAsync(string expected, Func<Task<string?>> point, Func<Task<Activity>> read,
        Action<Activity>? report=null)
    {
        if (await point()!=expected) throw new DriveException("Ownership");
        var final=await read();
        report?.Invoke(final);
        if (!final.Idle)
            throw new DriveException(final.Errors!=0 || final.Full ? "CacheError" : "ActiveTransfer");
    }
    public static bool MayStop(SessionKey active, SessionKey? saved, bool authenticated, int pid, long began,
        string? exe) => authenticated && saved == active && pid == active.Pid && began == active.StartedUtc
            && string.Equals(active.Exe,exe,StringComparison.OrdinalIgnoreCase);
}
