using System.Windows.Threading;
using System.Net.NetworkInformation;

namespace Drive.App.Services;

/// <summary>Refresh the local VFS while visible. Re-evaluate transports on network and power events.</summary>
internal sealed class DriveMonitor : IDisposable
{
    private readonly Dashboard dashboard;
    private readonly Dispatcher dispatcher;
    private readonly SurfaceEvents events;
    private readonly DispatcherTimer samples = new(DispatcherPriority.Background);
    private readonly DispatcherTimer retry = new(DispatcherPriority.Background);
    private bool refreshing, disposed, paused;
    private readonly RefreshSignals signals=new();
    private bool Visible { get; set; }
    public void SetVisible(bool status)
    {
        if (disposed || Visible==status) return;
        Visible=status;
        if (status) _=RefreshAsync(false);
        else Schedule();
    }
    private bool Active => !disposed && !paused && events.Available && dashboard.Ready;

    public DriveMonitor(Dispatcher dispatcher, Dashboard dashboard)
    {
        this.dispatcher=dispatcher;
        this.dashboard = dashboard;
        events = new SurfaceEvents(dispatcher);
        events.Changed += PauseTimers;
        events.Settled += () =>
        {
            foreach (var d in dashboard.Drives.Where(x => x.Live))
            {
                d.RecheckNeeded = true;
                d.ReevaluateNeeded = true;
            }
            _ = RefreshAsync(true);
        };
        dashboard.PropertyChanged += Reschedule;
        dashboard.WorkerEnded += WorkerEnded;
        samples.Tick += async (_, _) => await RefreshAsync(false);
        retry.Tick += async (_, _) => await RefreshAsync(false);
    }

    private void WorkerEnded() => dispatcher.InvokeAsync(() =>
    {
        if (disposed) return;
        signals.WorkerExited();
        _=RefreshAsync(false);
    });
    private void Reschedule(object? sender, PropertyChangedEventArgs e) => Schedule();
    public void Pause(bool value) { paused = value; Schedule(); }
    private void PauseTimers() { samples.Stop(); retry.Stop(); }

    private void Schedule()
    {
        PauseTimers();
        if (!Active || refreshing) return;
        if (signals.Pending || dashboard.Drives.Any(d => d.Live && d.ReevaluateNeeded && !d.Working))
        {
            samples.Interval = TimeSpan.FromSeconds(4);
            samples.Start();
        }
        else if (Visible && dashboard.Drives.Any(x => x.UsesVfs))
        {
            samples.Interval = TimeSpan.FromSeconds(events.Battery ? 15 : 5);
            samples.Start();
        }
        var next = dashboard.Drives.Where(x => x.RetryAt != null && !x.Working)
            .Select(x => x.RetryAt).Concat(dashboard.RouteRetries).Min();
        if (next != null)
        {
            retry.Interval = TimeSpan.FromMilliseconds(Math.Max(1000, (next.Value - DateTimeOffset.UtcNow).TotalMilliseconds));
            retry.Start();
        }
    }

    private async Task RefreshAsync(bool networkEvent)
    {
        if (disposed) return;
        if (networkEvent) signals.NetworkChanged();
        if (refreshing || !Active) return;
        networkEvent=signals.Start(dashboard.Drives.Any(d=>d.Working && d.UsesVfs));
        refreshing = true;
        PauseTimers();
        try
        {
            var drives = dashboard.Drives.ToArray();
            var allowProbe = Visible || !events.Battery;
            await Task.WhenAll(drives.Select(d => d.PollAsync(dashboard.Components, d.RecheckNeeded && allowProbe)));
            if (!Active) return;
            await dashboard.UpdateRoutesAsync(networkEvent);
            if (!Active) return;
            if (networkEvent)
            {
                foreach (var drive in dashboard.Drives.ToArray())
                {
                    if (!Active) return;
                    if (dashboard.Drives.Contains(drive)) await drive.TryLocalRecoveryAsync();
                }
            }
            var due = dashboard.Drives.Where(d => d.ShouldRetry(networkEvent)).ToArray();
            if (due.Length > 0)
            {
                bool online = NetworkInterface.GetIsNetworkAvailable();
                var stopped = new HashSet<Guid>();
                foreach (var d in due)
                {
                    if (!Active) break;
                    if (d.Model.NasId is Guid id && stopped.Contains(id)) { d.SkipBatch(); continue; }
                    if (!dashboard.Drives.Contains(d) || !d.ShouldRetry(networkEvent)) continue;
                    if (!online) d.WaitForNetwork();
                    else await d.RetryAsync(dashboard.Components);
                    if (d.Model.NasId.HasValue && d.StopBatch)
                        stopped.Add(d.Model.NasId.Value);
                }
            }
        }
        catch (Exception ex) { Vault.Log(DriveException.Classify(ex)); }
        finally { refreshing = false; Schedule(); }
    }

    public void Dispose()
    {
        disposed = true;
        PauseTimers();
        dashboard.PropertyChanged -= Reschedule;
        dashboard.WorkerEnded -= WorkerEnded;
        events.Dispose();
    }
}
