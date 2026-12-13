using System.Collections.ObjectModel;
using static Drive.App.Services.Strings;

namespace Drive.App.ViewModels;

public sealed partial class Dashboard : INotifyPropertyChanged
{
    private readonly Vault vault;
    public Components Components { get; private set; } = new(null, "", "");
    public ObservableCollection<DriveVm> Drives { get; } = [];
    public string Version => "v" + typeof(Dashboard).Assembly.GetName().Version!.ToString(3);
    public System.Windows.Media.Brush StatusDot => Drives.Count == 0 ? System.Windows.Media.Brushes.Gray :
        Drives.Any(x => x.Online) ? System.Windows.Media.Brushes.SeaGreen : System.Windows.Media.Brushes.IndianRed;
    public bool HasDrives => Displayed.Count > 0;
    public string Total => Format("Total", Displayed.Count(x => x.Online), Displayed.Count);
    public int PickedCount => Displayed.Count(d=>d.QuickPick && !d.Live);
    public BatchAction QuickMode => DriveBatch.Next(HasLive,PickedCount);
    public bool CanQuickToggle => Ready && (QuickMode==BatchAction.ConnectPicked ?
        Displayed.Any(d=>d.QuickPick && d.CanPick) : CanToggleAll);
    public string QuickAction => Ready && QuickMode==BatchAction.ConnectPicked ?
        Format("TraySelected",PickedCount) : AllLabel;
    public string Guidance => Get(Components.WebDavIssue ?? "NeedTools");
    public Visibility SetupLink => Components.WebDavIssue=="MissingWinFsp" ? Visibility.Visible : Visibility.Collapsed;

    // Check only WinFsp. Keep the verified rclone, mapped drives and any pending writes intact.
    public bool RefreshWinFsp()
    {
        var version=WindowsHost.WinFspVersion();
        if (version!=Components.WinFspVersion)
        {
            Components=Components with { WinFspVersion=version };
            if (Components.Ready)
                foreach (var drive in Drives) drive.ClearSetupError();
            Notify();
        }
        return Components.Ready;
    }
    public string ComponentInfo => $"{WindowsHost.Platform.ToString().ToUpperInvariant()}     ·     rclone {VersionText(Components.RcloneVersion)}     ·     WinFsp {VersionText(Components.WinFspVersion)}";
    private static string VersionText(string value) => value.Length > 0 ? value : Get("Missing");
    public Visibility Empty => Displayed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MissingTools => !Ready || Components.Ready || Drives.All(d=>d.Model.Mode==ConnectionMode.Smb)
        ? Visibility.Collapsed : Visibility.Visible;
    public bool Ready { get; private set; }
    public event Action? WorkerEnded;
    public event Action<DriveVm>? ApprovalReady;
    public event PropertyChangedEventHandler? PropertyChanged;

    public Dashboard(Vault vault)
    {
        this.vault = vault;
        foreach (var p in vault.Data.Expand()) Drives.Add(Create(p));
        RebuildRoutes();
    }

    private DriveVm Create(Profile p)
    {
        var item = new DriveVm(vault, p);
        item.ApprovalReady += d => ApprovalReady?.Invoke(d);
        item.WorkerEnded += () => WorkerEnded?.Invoke();
        item.PropertyChanged += (_, _) =>
        {
            PropertyChanged?.Invoke(this, new(nameof(Total)));
            PropertyChanged?.Invoke(this, new(nameof(StatusDot)));
            PropertyChanged?.Invoke(this, new(nameof(HasLive)));
            PropertyChanged?.Invoke(this, new(nameof(AllMode)));
            PropertyChanged?.Invoke(this, new(nameof(AllLabel)));
            PropertyChanged?.Invoke(this, new(nameof(CanToggleAll)));
            PropertyChanged?.Invoke(this, new(nameof(QuickMode)));
            PropertyChanged?.Invoke(this, new(nameof(CanQuickToggle)));
            PropertyChanged?.Invoke(this, new(nameof(QuickAction)));
        };
        return item;
    }

    public async Task InspectAsync(bool startup = false)
    {
        Ready = false;
        Notify();
        try
        {
            Components = await WindowsHost.InspectAsync(vault.Data.RclonePath);
            if (Components.Ready)
                foreach (var drive in Drives) drive.ClearSetupError();
            if (startup)
            {
                // Keep different endpoints independent, but never fan out repeated logins to one NAS.
                async Task StartGroup(IEnumerable<DriveVm> members)
                {
                    bool stop = false;
                    foreach (var d in members)
                    {
                        await d.InitializeAsync(Components,stop);
                        stop |= d.StopBatch;
                    }
                }
                await Task.WhenAll(Drives.GroupBy(d => d.Model.NasId ?? d.Model.Id).Select(StartGroup));
                foreach (var route in routes.Values)
                {
                    route.Restore(true);
                    if (route.Requested) await route.ReconcileAsync();
                }
                UpdateDisplayed();
            }
        }
        finally { Ready = true; Notify(); }
    }

    public void Update(DriveVm? old, Profile? replacement)
    {
        if (old?.Model.NasId != null || replacement?.NasId != null) throw new DriveException("BadMode");
        if (!Ready || (old != null && (!Drives.Contains(old) || !old.Editable || vault.LoadSmb(old.Model)!=null)))
            throw new DriveException("Busy");
        var list = new List<Profile>(vault.Data.Profiles);
        int index = old == null ? list.Count : list.IndexOf(old.Model);
        if (old != null)
        {
            if (vault.Outstanding(old.Model) && (replacement == null || !old.Model.SameTarget(replacement)
                || old.Model.ReadOnly != replacement.ReadOnly || old.Model.FullCache != replacement.FullCache))
                throw new DriveException("Pending");
            list.RemoveAt(index);
            if (replacement != null && (!old.Model.SameTarget(replacement) || old.Model.ReadOnly != replacement.ReadOnly))
                replacement = replacement with { Id = Guid.NewGuid() };
        }
        if (replacement != null) list.Insert(index, replacement);
        vault.Save(vault.Data with { Profiles = list });
        if (old != null) Drives.RemoveAt(index);
        if (replacement != null) Drives.Insert(index, Create(replacement));
        UpdateDisplayed();
        Notify();
    }

    public IReadOnlyList<SmbNas> Servers => vault.Data.Servers;
    public DriveVm[] Group(Guid id) => Drives.Where(d => d.Model.NasId == id).ToArray();

    public DriveVm[] PendingSwitch(DriveVm selected) => Drives
        .Where(d => d.NeedsApproval && (selected == d || RoutePolicy.SameSwitchGroup(selected.Model,d.Model))).ToArray();

    public void SaveGroup(SmbNas? old, SmbNas? next)
    {
        if (!Ready) throw new DriveException("Busy");
        var settings = vault.Data.ReplaceServer(old?.Id, next);
        var changed = settings.Expand();
        var current = Drives.ToDictionary(d => d.Model.Id);
        if (old != null)
        {
            foreach (var item in Group(old.Id))
            {
                var replacement = changed.FirstOrDefault(p => p.Id == item.Model.Id);
                if (replacement == item.Model) continue;
                if (!item.Editable || item.Live || vault.LoadSmb(item.Model) != null) throw new DriveException("GroupBusy");
                if (vault.Outstanding(item.Model)) throw new DriveException("Pending");
            }
        }
        var rows = changed.Select(p => current.TryGetValue(p.Id, out var existing) && p == existing.Model
            ? existing : Create(p)).ToArray();
        vault.Save(settings);
        Drives.Clear();
        foreach (var vm in rows) Drives.Add(vm);
        RebuildRoutes();
        Notify();
    }

    private void Notify() => PropertyChanged?.Invoke(this, new(null));
}
