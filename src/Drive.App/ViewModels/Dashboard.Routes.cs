using static Drive.App.Services.Strings;
using System.Collections.ObjectModel;

namespace Drive.App.ViewModels;

public sealed partial class Dashboard
{
    private readonly Dictionary<Guid,UnifiedRoute<DriveVm>> routes = [];
    public ObservableCollection<DriveVm> Displayed { get; } = [];
    public bool CanFill => Ready && Displayed.Any(d=>d.CanPick);
    public bool HasLive => Drives.Any(d=>d.Live);
    public BatchAction AllMode => DriveBatch.Next(HasLive);
    public string AllLabel => !Ready ? Get("TrayWorking") :
        Get(AllMode==BatchAction.DisconnectAll ? "DisconnectAll" : "ConnectAll");
    public bool CanToggleAll => Ready && !Drives.Any(d=>d.Working) &&
        (HasLive ? Drives.Any(d=>d.Live && d.CanToggle) : CanFill);
    public IEnumerable<DateTimeOffset?> RouteRetries => routes.Values.Select(x => x.RetryAt);
    public event Action? DisplayChanged;

    private void RebuildRoutes()
    {
        var prior = new Dictionary<Guid,UnifiedRoute<DriveVm>>(routes);
        routes.Clear();
        foreach (var server in Servers.Where(n => n.RootDrive != null))
        {
            var rows = Group(server.Id);
            var binding = server.Binding(server.Shares.First(s=>s.Letter.HasValue).Name);
            async Task<bool> Local() => await LocalNas.ProblemAsync(binding) == null;
            async Task BeforeReturn()
            {
                if (!await Local()) throw new DriveException("LanChanged");
            }
            var route = new UnifiedRoute<DriveVm>(rows,Local,(d,live,approve) =>
                d.SetConnectedAsync(Components,live,approve ? BeforeReturn : null));
            if (prior.TryGetValue(server.Id,out var old) && old.Root == route.Root)
            {
                if (old.Local.SequenceEqual(route.Local)) route = old;
                else route.Restore(false,old.Local.Where(old.HasIntent).Select(x => x.Model.Id));
            }
            routes.Add(server.Id,route);
        }
        UpdateDisplayed();
    }

    private void UpdateDisplayed()
    {
        var visible = Drives.Where(d => !d.Model.Managed || routes[d.Model.NasId!.Value].Visible(d)).ToArray();
        if (Displayed.SequenceEqual(visible)) return;
        Displayed.Clear();
        foreach (var d in visible) Displayed.Add(d);
        DisplayChanged?.Invoke();
        Notify();
    }

    private async Task<T> ExclusiveAsync<T>(Func<Task<T>> action)
    {
        if (!Ready) throw new DriveException("Busy");
        Ready=false;
        Notify();
        try { return await action(); }
        finally { UpdateDisplayed(); Ready=true; Notify(); }
    }

    public async Task UpdateRoutesAsync(bool networkEvent,bool manual=false)
    {
        if (!Ready) return;
        var due=routes.Values.Where(r => (manual && r.Requested) ||
            r.Due(networkEvent,DateTimeOffset.UtcNow)).ToArray();
        if (due.Length == 0) return;
        await ExclusiveAsync(async () =>
        {
            foreach (var r in due) await r.ReconcileAsync();
            return true;
        });
    }

    public DriveVm[] ReturnTargets(DriveVm root)
    {
        var route=routes[root.Model.NasId!.Value];
        return route.Local.Where(route.HasIntent).ToArray();
    }

    public Task<DriveVm[]> ReturnAsync(DriveVm root) => ExclusiveAsync(async () =>
    {
        if (!Drives.Contains(root) || !root.NeedsApproval) throw new DriveException("Busy");
        return await routes[root.Model.NasId!.Value].ReconcileAsync(true);
    });

    public Task<DriveVm[]> DisconnectAllAsync(DisconnectPlan<DriveVm> plan)
    {
        if (!CanToggleAll || !plan.Matches(Drives)) throw new DriveException("TrayChanged");
        return ExclusiveAsync(async () =>
        {
            foreach (var item in Drives) item.CancelConnectionRequest();
            try
            {
                // Each drive keeps its normal ownership, transfer and open-file checks.
                // Wait for independent WebDAV idle checks concurrently.
                return await plan.ReleaseAsync(d=>d.SetConnectedAsync(Components,false));
            }
            finally { foreach (var route in routes.Values) route.EndRequests(); }
        });
    }

    public Task<DriveVm[]> ConnectAsync(IEnumerable<DriveVm> drives)
    {
        var selection=drives.ToArray();
        // Also notice installations performed outside the app since the last scan.
        if (Ready && Components.WebDavIssue=="MissingWinFsp" &&
            selection.Any(d=>d.Model.Managed || d.Model.Mode!=ConnectionMode.Smb)) RefreshWinFsp();
        return ChangeAsync(selection,true);
    }
    public Task<DriveVm[]> DisconnectAsync(IEnumerable<DriveVm> drives) => ChangeAsync(drives,false);

    private Task<DriveVm[]> ChangeAsync(IEnumerable<DriveVm> drives,bool connect)
    {
        var picked = drives.Where(Drives.Contains).Distinct().ToArray();
        return ExclusiveAsync(async () =>
        {
            var errors=new List<DriveVm>();
            foreach (var batch in picked.GroupBy(d => d.Model.NasId ?? d.Model.Id))
            {
                if (routes.TryGetValue(batch.Key,out var route))
                {
                    errors.AddRange(connect ? await route.ConnectAsync(batch) : await route.DisconnectAsync(batch));
                    continue;
                }
                bool stop=false;
                foreach (var d in batch)
                {
                    if (d.Live == connect) continue;
                    if (stop) { d.SkipBatch(); errors.Add(d); continue; }
                    if (!d.CanToggle || !await d.SetConnectedAsync(Components,connect))
                    {
                        errors.Add(d);
                        if (connect && d.StopBatch) stop=true;
                    }
                }
            }
            return errors.ToArray();
        });
    }
}
