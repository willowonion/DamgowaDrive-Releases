using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Drive.Core;

public sealed record SessionKey(int Pid, long StartedUtc, string Exe, int Port, string Secret)
{
    public override string ToString() => $"rclone #{Pid}";
}

public sealed record Activity(int Queued, int Uploading, int Errors, bool Full, int Transfers)
{
    public bool Idle => Queued == 0 && Uploading == 0 && Errors == 0 && !Full && Transfers == 0;
    public static Activity Parse(JsonElement vfs, JsonElement core)
    {
        try
        {
            var cache = vfs.GetProperty("diskCache");
            int Count(string key) => cache.GetProperty(key).GetInt32() is >= 0 and var n
                ? n : throw new DriveException("UnknownTransfers");
            int transfers = core.TryGetProperty("transferring", out var list)
                ? list.GetArrayLength() : 0;
            return new(Count("uploadsQueued"), Count("uploadsInProgress"), Count("erroredFiles"),
                cache.GetProperty("outOfSpace").GetBoolean(), transfers);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or FormatException)
        {
            throw new DriveException("UnknownTransfers");
        }
    }
}

/// <summary>One locally authenticated rcd per profile. Disposing the client never kills a mount.</summary>
public sealed class Control : IDisposable
{
    private readonly Process process;
    private readonly HttpClient http;
    private bool authenticated;
    public SessionKey Key { get; }
    public bool Exited => process.HasExited;
    public ProcessRam Memory() => ProcessRam.Read(process);

    public void WatchExit(Action callback)
    {
        process.Exited += (_, _) => callback();
        process.EnableRaisingEvents = true;
    }

    private Control(Process process, SessionKey key)
    {
        this.process = process;
        Key = key;
        http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{key.Port}/"),
            Timeout = Timeout.InfiniteTimeSpan
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes("drive:" + key.Secret)));
    }

    // Applied only to a new worker. Never remount a drive to change buffers.
    public static int BufferMiB(Architecture arch) => arch==Architecture.Arm64 ? 4 : 8;

    public static async Task<Control> StartAsync(Rclone rclone, Profile p, string obscured, string cache)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var si = rclone.Command("rcd", "--rc-addr", "127.0.0.1:0", "--cache-dir", cache,
            "--use-json-log", "--log-level", "NOTICE", "--contimeout", "12s", "--timeout", "1m",
            "--buffer-size", BufferMiB(RuntimeInformation.ProcessArchitecture)+"Mi");
        Rclone.Configure(si, p, obscured);
        si.Environment["RCLONE_RC_USER"] = "drive";
        si.Environment["RCLONE_RC_PASS"] = secret;
        var server = new Process { StartInfo = si };
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ErrorDataReceived += (_, a) =>
        {
            if (ready.Task.IsCompleted) return;
            if (a.Data == null) { ready.TrySetException(new DriveException("ControlError")); return; }
            var match = Regex.Match(a.Data, @"Serving remote control on http://127\.0\.0\.1:(\d+)/");
            if (match.Success && int.TryParse(match.Groups[1].Value, out var port)) ready.TrySetResult(port);
        };
        if (!server.Start()) throw new DriveException("ControlError");
        try
        {
            server.StandardInput.Close();
            server.BeginErrorReadLine();
            server.BeginOutputReadLine();
            var port = await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
            var session = new Control(server, new SessionKey(server.Id, server.StartTime.ToUniversalTime().Ticks,
                rclone.Executable, port, secret));
            // Fail closed if this rclone build did not enable authentication.
            using var bare = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                { Timeout = TimeSpan.FromSeconds(4) };
            using var probe = await bare.PostAsJsonAsync(new Uri(session.http.BaseAddress!, "core/pid"), new { });
            if (probe.StatusCode != HttpStatusCode.Unauthorized) throw new DriveException("ControlError");
            await session.VerifyAsync();
            return session;
        }
        catch
        {
            // Mount has never been requested at this point.
            if (!server.HasExited) server.Kill();
            server.Dispose();
            throw;
        }
    }

    public static Control? Restore(SessionKey key)
    {
        Process process;
        try { process = Process.GetProcessById(key.Pid); }
        catch (ArgumentException) { return null; }
        if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != key.StartedUtc)
        {
            process.Dispose();
            return null;
        }
        if (!string.Equals(process.MainModule?.FileName, key.Exe, StringComparison.OrdinalIgnoreCase))
            throw new DriveException("ControlError");
        return new Control(process, key);
    }

    public async Task VerifyAsync()
    {
        if (Exited || (await CallAsync("core/pid")).GetProperty("pid").GetInt32() != Key.Pid)
            throw new DriveException("ControlError");
        authenticated = true;
    }

    // Explicit force exit only. Never find workers by process name and never kill a process tree.
    public async Task StopOwnedAsync(SessionKey? saved)
    {
        if (Exited) return;
        if (!ShutdownPolicy.MayStop(Key, saved, authenticated, process.Id,
            process.StartTime.ToUniversalTime().Ticks, process.MainModule?.FileName))
            throw new DriveException("Ownership");
        try
        {
            // Give a responsive worker a short chance to close its filesystem first.
            await CallAsync("core/quit", seconds:2);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or DriveException or JsonException) { }
        if (!Exited)
        {
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (TimeoutException)
            {
                if (!Exited)
                {
                    process.Kill(entireProcessTree:false);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                }
            }
        }
    }

    public async Task<JsonElement> CallAsync(string method, object? data = null, int seconds = 6)
    {
        if (Exited) throw new DriveException("WorkerLost");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var result = await http.PostAsJsonAsync(method, data ?? new { }, timeout.Token);
        if (!result.IsSuccessStatusCode)
            throw new DriveException(method switch
            {
                "mount/mount" => "MountFailed", "mount/unmount" => "UnmountFailed",
                "vfs/stats" or "core/stats" => "UnknownTransfers", _ => "ControlError"
            });
        return await result.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
    }

    public async Task MountAsync(Profile profile)
    {
        var types = (await CallAsync("mount/types")).GetProperty("mountTypes");
        if (!types.EnumerateArray().Any(t => t.GetString() == "cmount"))
            throw new DriveException("NoCmount");
        await CallAsync("mount/mount", profile.MountRequest(), 45);
    }

    public async Task<string?> FindPointAsync(Profile p)
    {
        var points = (await CallAsync("mount/listmounts")).GetProperty("mountPoints");
        if (points.GetArrayLength() == 0) return null;
        if (points.GetArrayLength() != 1) throw new DriveException("ControlError");
        var point = points[0].GetProperty("MountPoint").GetString();
        if (!string.Equals(point?.TrimEnd('\\'), p.Point, StringComparison.OrdinalIgnoreCase))
            throw new DriveException("ControlError");
        return point;
    }

    public async Task<bool> ProbeAsync(Profile p)
    {
        var reply = await CallAsync("operations/stat", new { fs = p.Remote + ":", remote = "" }, 12);
        return reply.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object;
    }

    public async Task<Activity> ReadActivityAsync() =>
        Activity.Parse(await CallAsync("vfs/stats"), await CallAsync("core/stats"));

    public async Task UnmountAsync(Profile p, Action<Activity>? report = null, Func<Task>? beforeSwitch = null)
    {
        var point = await FindPointAsync(p) ?? throw new DriveException("UnmountFailed");
        await ShutdownPolicy.WaitForIdleAsync(ReadActivityAsync, Task.Delay, report);
        if (beforeSwitch != null) await beforeSwitch();
        // All normal releases use the final guard, including exit and manual disconnect.
        await VerifyAsync();
        await ShutdownPolicy.FinalCheckAsync(point, () => FindPointAsync(p), ReadActivityAsync, report);
        await CallAsync("mount/unmount", new { mountPoint = point }, 40);
        // The driver may unregister after the RPC returns. Never send a second unmount blindly.
        for (int i=0; i<10; i++)
        {
            if (await FindPointAsync(p) == null) return;
            await Task.Delay(250);
        }
        throw new DriveException("UnmountFailed");
    }

    public async Task QuitEmptyAsync(Profile p)
    {
        if (Exited) return;
        if (await FindPointAsync(p) != null) throw new DriveException("Busy");
        try { await CallAsync("core/quit"); }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException
            || Exited) { /* The process can close the connection before sending the response. */ }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await process.WaitForExitAsync(deadline.Token);
    }

    public void Dispose() { http.Dispose(); process.Dispose(); }
}
