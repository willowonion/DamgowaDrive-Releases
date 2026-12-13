using System.Runtime.InteropServices;
using System.Windows.Threading;
using static Drive.App.ViewModels.DriveActions;
using Forms = System.Windows.Forms;
using static Drive.App.Services.Strings;

namespace Drive.App;

// Connections, monitoring and the tray outlive both optional WPF windows.
internal sealed class TrayHost : DispatcherObject, IDisposable
{
    private readonly Vault vault;
    private readonly Dashboard dashboard;
    private readonly DriveActions actions;
    private readonly Forms.NotifyIcon tray;
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly DriveMonitor monitor;
    private readonly TrayIdle idle = new(RuntimeInformation.ProcessArchitecture==Architecture.Arm64);
    private readonly DispatcherTimer release = new(DispatcherPriority.ApplicationIdle);
    private readonly QuickInbox inbox = new();
    private MainWindow? main;
    private QuickWindow? quick;
    private Guid? selected;
    private Rect? bounds;
    private bool maximized;
    private bool allowClose,exiting,dialog,forcing,disposed;
    internal bool Exiting => exiting;
    internal bool Dialog { get=>dialog; set=>dialog=value; }
    private bool Available() => !disposed && !dialog && !exiting && !allowClose;
    private Window? PromptOwner() => main is { IsVisible:true } && main.WindowState!=WindowState.Minimized ? main : null;
    private void FocusDrive(DriveVm d)
    {
        selected=d.Model.Id;
        main?.SelectDrive(d);
    }

    internal TrayHost(Vault vault)
    {
        this.vault=vault;
        dashboard=new Dashboard(vault);
        actions=new DriveActions(dashboard,Available,(text,_)=>Task.FromResult(ConfirmText(text)),
            text=> { if (!exiting) Warn(text); },ShowSetup,FocusDrive);
        monitor=new DriveMonitor(Dispatcher,dashboard);
        release.Interval=idle.Grace;
        release.Tick+=ReleaseHidden;
        tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = Get("Title") + " " + dashboard.Version, ContextMenuStrip = menu, Visible = true
        };
        dashboard.ApprovalReady += item =>
        {
            if ((PromptOwner()==null && quick?.IsVisible!=true) && dashboard.PendingSwitch(item).Length <= 1)
                tray.ShowBalloonTip(7000, Get("Title"), item.Model.Point + " " + Get("SwitchHint"), Forms.ToolTipIcon.Info);
        };
        tray.BalloonTipClicked += (_,_) => QueueQuick(Forms.Cursor.Position);
        tray.MouseClick += OnTrayClick;
        menu.Opening += BuildMenu;
        menu.Items.Add(Get("Show"));
        menu.Closed+=(_,_)=>Dispatcher.InvokeAsync(ForgetMenu,DispatcherPriority.ApplicationIdle);
    }

    internal void Start()
    {
        if (!vault.Data.StartInTray || !dashboard.HasDrives) Reveal();
        _ = Inspect(true);
    }

    private void ForgetMenu()
    {
        if (disposed || menu.Visible) return;
        // Generated items include closures over individual drive models.
        ClearMenu();
        menu.Items.Add(Get("Show"));
    }

    private void ClearMenu()
    {
        while (menu.Items.Count>0)
        {
            var item=menu.Items[0];
            menu.Items.RemoveAt(0);
            item.Dispose();
        }
    }

    internal void MainClosed(MainWindow window,Guid? last)
    {
        if (main!=window) return;
        if (last.HasValue) selected=last;
        main=null;
        if (disposed || allowClose || Dispatcher.HasShutdownStarted) return;
        idle.ReleasedView();
        VisibilityChanged();
    }

    private void VisibilityChanged()
    {
        if (disposed || allowClose || Dispatcher.HasShutdownStarted) return;
        var popupVisible=quick?.IsVisible==true;
        monitor.SetVisible(popupVisible || PromptOwner()!=null);
        release.Stop();
        if (!popupVisible && (main==null || quick!=null)) release.Start();
    }

    private void ReleaseHidden(object? sender,EventArgs args)
    {
        release.Stop();
        if (disposed || exiting || allowClose || Dispatcher.HasShutdownStarted || quick?.IsVisible==true) return;
        if (quick!=null)
        {
            // Closing detaches all view listeners. The inbox holds deferred errors.
            quick.Close();
            idle.ReleasedView();
        }
        if (idle.Collect(Environment.TickCount64,main==null && quick==null && !menu.Visible,
            dialog || !dashboard.Ready || dashboard.Drives.Any(d=>d.Working)))
        {
            // One idle collection after UI disposal, never a periodic working-set trim.
            GC.Collect(GC.MaxGeneration,GCCollectionMode.Aggressive,blocking:true,compacting:true);
        }
    }

    internal void Reveal()
    {
        if (!Available()) return;
        quick?.Hide();
        if (main==null)
        {
            ((App)Application.Current).EnsurePalette();
            var window=new MainWindow(this,vault,dashboard,actions,selected);
            main=window;
            Application.Current.MainWindow=window;
            if (bounds is Rect r && !r.IsEmpty && r.Width>0 && r.Height>0 &&
                r.IntersectsWith(new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,
                    SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight)))
            {
                window.WindowStartupLocation=WindowStartupLocation.Manual;
                window.Left=r.Left; window.Top=r.Top; window.Width=r.Width; window.Height=r.Height;
                if (maximized) window.WindowState=WindowState.Maximized;
            }
            window.Closing+=(_,_) =>
            {
                bounds=window.RestoreBounds;
                maximized=window.WindowState==WindowState.Maximized;
            };
            window.StateChanged+=(_,_)=>VisibilityChanged();
            window.IsVisibleChanged+=(_,_)=>VisibilityChanged();
        }
        main.Show();
        if (main.WindowState==WindowState.Minimized) main.WindowState=WindowState.Normal;
        main.Activate();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        release.Stop();
        monitor.Dispose();
        tray.Visible=false;
        var icon=tray.Icon;
        tray.Dispose();
        icon?.Dispose();
        menu.Dispose();
    }

    private bool openingQuick;
    private void OnTrayClick(object? sender,Forms.MouseEventArgs e)
    {
        var point=Forms.Cursor.Position;
        var command=TrayClick.Decide(e.Button==Forms.MouseButtons.Left,Available(),
            quick?.IsVisible==true,quick?.JustDismissedAt(point)==true);
        if (command==TrayCommand.Close) quick?.Hide();
        if (command==TrayCommand.Open) QueueQuick(point);
    }

    private void QueueQuick(System.Drawing.Point point)
    {
        if (openingQuick || !Available() || Dispatcher.HasShutdownStarted) return;
        openingQuick=true;
        // Return to the shell before activating the WPF popup, including in the
        // notification overflow panel. Do not wait for the double-click interval.
        Dispatcher.InvokeAsync(() =>
        {
            openingQuick=false;
            if (!Available() || Dispatcher.HasShutdownStarted || menu.Visible) return;
            try
            {
                ShowQuick(point);
                Vault.Log("QuickShown");
            }
            catch (Exception error)
            {
                Vault.Log("QuickFailed." + error.GetBaseException().GetType().Name);
                quick?.Hide();
                tray.ShowBalloonTip(5000, Get("Title"), Get("TrayFailed"), Forms.ToolTipIcon.Warning);
            }
        },System.Windows.Threading.DispatcherPriority.Background);
    }

    private QuickWindow? ShowQuick(System.Drawing.Point point)
    {
        if (!Available()) return null;
        if (quick == null)
        {
            ((App)Application.Current).EnsurePalette();
            var popup=new QuickWindow(dashboard,Reveal,Available,inbox,ShowSetup);
            quick=popup;
            popup.IsVisibleChanged += (_,_) => VisibilityChanged();
            popup.Closed += (_,_) =>
            {
                if (quick==popup) quick=null;
                if (!disposed && !allowClose) monitor.SetVisible(PromptOwner()!=null);
            };
        }
        if (!quick.IsVisible) quick.Pop(point);
        return quick;
    }

    internal async Task Inspect(bool startup = false)
    {
        try { await dashboard.InspectAsync(startup); Vault.Log("Scan"); }
        catch (Exception error) { Warn(Get(DriveException.Classify(error))); }
    }

    internal void ShowSetup()
    {
        if (!Available() || dashboard.Components.WebDavIssue!="MissingWinFsp") return;
        dialog=true;
        try
        {
            quick?.Hide();
            ((App)Application.Current).EnsurePalette();
            WebDavSetup.OpenDialog(dashboard,PromptOwner());
        }
        finally { dialog=false; }
    }

    internal void Warn(string text)
    {
        var owner = PromptOwner();
        bool prior = dialog;
        dialog=true;
        try { MessageBox.Show(owner,text,Get("Title"),MessageBoxButton.OK,MessageBoxImage.Warning); }
        finally { dialog=prior; }
    }

    private bool Confirm(string question) => ConfirmText(Get(question));
    private bool ConfirmText(string text)
    {
        var owner = PromptOwner();
        dialog = true;
        try
        {
            return MessageBox.Show(owner, text, Get("Title"), MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        finally { dialog = false; }
    }

    private void AddMemoryReading()
    {
        // A snapshot on demand only. No timer, disk log or network request.
        try
        {
            using var app=Process.GetCurrentProcess();
            var workers=dashboard.Drives.Where(d=>d.UsesVfs).Select(d=>d.WorkerReading()).ToArray();
            var value=RamSnapshot.Sum(ProcessRam.Read(app),workers);
            string MiB(long bytes) => (bytes/1048576d).ToString("N1");
            menu.Items.Add(Format(value.PrivateOnly ? "RamTotal" : "RamShared",MiB(value.Total))).Enabled=false;
            menu.Items.Add(Format("RamDetail",MiB(value.App),value.Workers,MiB(value.WebDav))).Enabled=false;
        }
        catch (Exception)
        {
            // A worker may finish while the menu is being constructed.
            menu.Items.Add(Get("RamMissing")).Enabled=false;
        }
    }

    private void BuildMenu(object? sender, CancelEventArgs e)
    {
        ClearMenu();
        var anchor = Forms.Cursor.Position;
        menu.Items.Add(Get("Quick"), null, (_,_) => QueueQuick(anchor)).Enabled = Available();
        menu.Items.Add(Get("Show"), null, (_, _) => Reveal()).Enabled = Available();
        menu.Items.Add(dashboard.Total).Enabled = false;
        AddMemoryReading();
        var batch = dashboard.AllMode;
        menu.Items.Add(dashboard.AllLabel,null,async (_,_)=>await actions.RunBatch(batch)).Enabled=dashboard.CanToggleAll && Available();
        if (dashboard.HasLive && dashboard.CanFill)
            menu.Items.Add(Get("Remaining"),null,async (_,_)=>await actions.ConnectMany()).Enabled=Available();
        foreach (var item in dashboard.Displayed)
        {
            var group = new Forms.ToolStripMenuItem($"{item.Model.Point}  {item.DisplayLabel.Replace("&","&&")}  ·  {item.State}");
            group.Enabled = dashboard.Ready && !dialog && !exiting;
            if (item.NeedsApproval)
                group.DropDownItems.Add(item.ApprovalText, null, async (_, _) => await actions.Approve(item));
            group.DropDownItems.Add(item.ToggleText, null, async (_, _) => await actions.Toggle(item)).Enabled = item.CanToggle;
            group.DropDownItems.Add(Get("Open"), null, (_, _) => actions.Open(item)).Enabled = item.CanOpen;
            menu.Items.Add(group);
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Get("Exit"), null, async (_, _) => await ExitAsync()).Enabled = dashboard.Ready && !dialog && !exiting;
        menu.Items.Add(Get("ForceExit"), null, async (_, _) => await ForceExitAsync()).Enabled = !dialog && !forcing;
    }

    internal async Task ForceExitAsync(string? blocked = null)
    {
        if (allowClose || forcing || dialog) return;
        dialog = true;
        bool confirmed;
        try
        {
            string context = blocked ?? Issues(dashboard.Drives.Where(d => d.Live || d.Working || vault.Outstanding(d.Model)));
            string message = (string.IsNullOrWhiteSpace(context) ? "" : context + "\n\n") + Get("ForceWarning");
            confirmed = MessageBox.Show(PromptOwner(), message, Get("ForceExit"), MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        finally { dialog = false; }
        if (!confirmed || allowClose) return;
        forcing = exiting = true;
        main?.SetExit("StopProgress");
        monitor?.Pause(true);
        var tasks = dashboard.Drives.Select(d => d.ForceCloseAsync()).ToArray();
        try
        {
            var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(7));
            if (results.Any(x => !x)) Vault.Log("ForceUnverified");
        }
        catch (TimeoutException) { Vault.Log("ForceTimeout"); }
        finally
        {
            Vault.Log("ForceExit");
            allowClose = true;
            Application.Current.Shutdown();
        }
    }

    internal async Task ExitAsync()
    {
        if (exiting || dialog || !dashboard.Ready) return;
        monitor?.Pause(true);
        try
        {
            var active = dashboard.Drives.Where(x => x.Working).ToArray();
            if (active.Length != 0)
            {
                await ForceExitAsync(Get("Busy") + "\n" + Issues(active));
                return;
            }
            var plan=new DisconnectPlan<DriveVm>(dashboard.Drives,d=>d.Session);
            if (plan.Targets.Length>0 && !Confirm("ExitConfirm")) return;
            if (dashboard.Drives.Any(x => !x.Live && vault.Outstanding(x.Model)) && !Confirm("ExitPending")) return;
            if (!dashboard.Ready || dashboard.Drives.Any(x=>x.Working) ||
                (plan.Targets.Length==0 ? dashboard.HasLive : !plan.Matches(dashboard.Drives)))
            {
                Warn(Get("TrayChanged"));
                return;
            }
            exiting = true;
            main?.SetExit("StopProgress");
            var blocked=await plan.ReleaseAsync(d=>d.SetConnectedAsync(dashboard.Components,false));
            if (forcing || allowClose) return;
            if (blocked.Length > 0)
            {
                FocusDrive(blocked[0]);
                await ForceExitAsync(Get("ExitBlocked") + "\n" + Issues(blocked));
                return;
            }
            Vault.Log("Exit");
            allowClose = true;
            Application.Current.Shutdown();
        }
        catch (Exception error)
        {
            if (!forcing && !allowClose) Warn(Get(DriveException.Classify(error)));
        }
        finally
        {
            if (!forcing && !allowClose) { exiting = false; main?.SetExit("Exit"); monitor?.Pause(false); }
        }
    }
}
