using System.Threading;
using System.Windows.Media;
using static Drive.App.Services.Strings;
using Snapshot = Drive.Core.Activity;

namespace Drive.App.ViewModels;

public sealed class DriveVm(Vault vault, Profile profile) : INotifyPropertyChanged, IRouteDrive
{
    public Profile Model { get; } = profile;
    private readonly SemaphoreSlim serial = new(1,1);
    private Control? worker;
    private SmbLease? smb;
    private Snapshot? activity;
    private string phase = "Offline";
    private string? reason, fallback;
    private bool smbLoginFailed;
    private bool recoveryBlocked, desired, unreachable, preferLan, stoppingNow;
    private DateTimeOffset lastProbe;
    private int attempts;
    public bool RecheckNeeded { get; set; }
    public bool ReevaluateNeeded { get; set; }
    public event Action? WorkerEnded;
    public event Action<DriveVm>? ApprovalReady;
    public DateTimeOffset? RetryAt { get; private set; }
    public bool Working { get; private set; }
    internal object? Session => (object?)worker ?? smb;
    public bool Live => Session != null;
    internal void CancelConnectionRequest()
    {
        desired=false;
        RetryAt=null;
        attempts=0;
        picked=false;
        preferLan=false;
        Notify();
    }
    public bool UsesVfs => worker != null;
    internal ProcessRam WorkerReading() => worker?.Memory() ?? throw new InvalidOperationException();
    public bool PendingWeb => vault.Outstanding(Model);
    public void OfferReturn(bool available)
    {
        if (Model.Role != GroupRole.Root) throw new DriveException("BadMode");
        bool prior = NeedsApproval;
        preferLan = available && UsesVfs;
        Notify();
        if (!prior && NeedsApproval) ApprovalReady?.Invoke(this);
    }
    public string ListName => Model.Role == GroupRole.Root ? Get("AllFolders") : Model.Name;
    public string ApprovalText => Get(Model.NasId.HasValue ? "ApproveGroup" : "Approve");
    public bool StopBatch => reason is "SmbDenied" or "SmbConflict" or "Auth";
    public bool NeedsApproval => preferLan && UsesVfs && !Working &&
        RoutePolicy.Plan(Transport.WebDav,Transport.Smb,activity) == SwitchAction.Ask;
    public bool Editable => !Working && !Live && !recoveryBlocked;
    public bool CanToggle => !Working && !recoveryBlocked && !stoppingNow;
    public bool CanOpen => Live && phase is ("Online" or "Unreachable") && !Working;
    public bool Online => phase == "Online";
    private bool picked;
    public bool CanPick => !Live && CanToggle;
    public bool QuickPick
    {
        get => picked && !Live;
        set { if (picked==value) return; picked=value; Notify(); }
    }
    public string QuickHint => CanOpen ? Get("Explore") : phase=="Error" ? Detail : Get("PickHint");
    public string QuickStatus => (Model.NasName == null ? "" : Model.NasName + "  ·  ") + ListStatus;
    public string TrayToggle => Get(Live ? "TrayDisconnect" : "Connect");
    public string ToggleText => Get(Live ? "Disconnect" : "Connect");
    public string State => Get(phase);
    public string Address => smb != null || Model.Mode == ConnectionMode.Smb ? Model.Lan!.Unc : Model.Address;
    public string? LastError => reason;
    internal void ClearSetupError()
    {
        if (reason=="MissingWinFsp" && !Live && !Working) StateChanged("Offline");
    }
    public string DisplayLabel => Model.NasName == null ? Model.Name : Model.NasName + "  ·  " + ListName;
    public string ExitDetail => $"{Model.Point}  {DisplayLabel}  ·  " +
        (Working ? State : Detail.Length > 0 ? Detail : State);
    public bool IsSmb => smb != null || Model.Mode == ConnectionMode.Smb;
    public string Protocol => !Live && Model.Mode == ConnectionMode.Automatic ? Get("Automatic") : IsSmb ? "SMB" : "WebDAV";
    public string ListStatus => Format("ListStatus", Protocol, State);
    public bool ShowCache => !IsSmb;
    public string ProtocolInfo => (IsSmb ? "SMB" : "WebDAV  ·  " + Model.Protocol) +
        (Model.Mode == ConnectionMode.Automatic || Model.Managed ? "  ·  " + Get("Automatic") : "");
    public string Access => Get(IsSmb ? "SmbRights" : Model.ReadOnly ? "ReadOnly" : "ReadWrite");
    public string Startup => Get(Model.AutoConnect ? "AutoOn" : "Manual");
    public string CacheInfo => Model.Mode == ConnectionMode.Smb ? "Windows" :
        Format("CacheInfo", Model.FullCache ? "Full" : "Writes", Model.MaxGiB, Model.AgeHours);
    public string ActivityTitle => Get(phase == "Error" || phase == "Unreachable" ? "Error" :
        Live ? IsSmb ? "SmbStatus" : "Activity" : "Connection");
    public string ActivityInfo => Working && phase == "Stopping" && activity is { Idle:false } ? Detail :
        Working && phase is ("Connecting" or "Reconnecting" or "Stopping" or "Switching") ? State :
        Detail is { Length: > 0 } message ? message : Get("ReadyHint");
    public string MountName => DisplayLabel + "  (" + Model.Point + ")";
    public bool ShowActivityBar => Working || activity is { Idle:false, Errors:0, Full:false };
    public string Detail
    {
        get
        {
            if (reason == "ActiveTransfer" && activity != null)
                return Format("Transfers",activity.Queued,activity.Uploading,activity.Transfers);
            if (reason != null) return Get(reason);
            if (smb != null) return Get("SmbActive");
            if (activity == null) return UsesVfs ? Get("UnknownTransfers") : "";
            if (activity.Full || activity.Errors > 0) return Get("CacheError");
            if (!activity.Idle) return Format("Transfers", activity.Queued,activity.Uploading,activity.Transfers);
            if (preferLan) return Get("SwitchHint");
            if (fallback != null) return Get(fallback);
            return Get("Idle");
        }
    }
    public Brush Dot => phase switch
    {
        "Online" when activity is { Errors: > 0 } or { Full:true } => Brushes.DarkOrange,
        "Online" => Brushes.SeaGreen, "Error" => Brushes.IndianRed, "Offline" => Brushes.Gray,
        "Unreachable" => Brushes.DarkOrange, _ => Brushes.DodgerBlue
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    private void Watch() => worker!.WatchExit(() => WorkerEnded?.Invoke());
    public bool ShouldRetry(bool networkEvent) => !Model.Managed && !stoppingNow && desired && Model.AutoReconnect && !Live && Editable
        && RecoveryPolicy.Transient(reason) && (networkEvent || RetryAt <= DateTimeOffset.UtcNow);
    public void SkipBatch() { RetryAt = null; StateChanged("Error","BatchSkipped"); }
    public void WaitForNetwork() { RetryAt = null; Notify(); }
    public async Task RetryAsync(Components components) => await ToggleAsync(components,true);

    public void RefreshIcon()
    {
        ExplorerIcons.Set(Model.Letter, vault.Data.ExplorerIcon && Live && phase is ("Online" or "Unreachable"));
    }

    private void StateChanged(string state, string? code = null)
    {
        if (phase != state || reason != code) Vault.Log(code ?? state, Model);
        if (state == "Online") { picked=false; attempts = 0; RetryAt = null; }
        else if (!Model.Managed && state == "Error" && !Live && desired && Model.AutoReconnect && RecoveryPolicy.Transient(code))
        {
            var battery = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus
                != System.Windows.Forms.PowerLineStatus.Online;
            var delay = RecoveryPolicy.Backoff(attempts++,battery);
            RetryAt = delay.HasValue ? DateTimeOffset.UtcNow + delay : null;
        }
        bool changed = phase != state;
        phase = state;
        if (changed && state is ("Online" or "Unreachable" or "Error" or "Offline")) RefreshIcon();
        reason = code;
        Notify();
    }

    // A certificate problem must not be retried against the public endpoint on every
    // network event. Returning home can still restore SMB, without invoking rclone.
    public async Task TryLocalRecoveryAsync()
    {
        if (!desired || !Model.AutoReconnect || !Editable || Model.Mode != ConnectionMode.Automatic
            || !RoutePolicy.MayUseSmb(Model,vault.Outstanding(Model))
            || !(reason?.StartsWith("Tls",StringComparison.Ordinal) == true || reason is "NeedTools" or "MissingWinFsp" or "MissingRclone")
            || !serial.Wait(0)) return;
        Working = true;
        Notify();
        try
        {
            if (await LocalNas.ProblemAsync(Model.Lan!) == null) await AttachSmbAsync();
        }
        catch (Exception error) { StateChanged("Error",DriveException.Classify(error)); }
        finally { Working = false; serial.Release(); Notify(); }
    }

    public async Task InitializeAsync(Components components, bool skipNewConnection = false)
    {
        if (stoppingNow) return;
        Working = true;
        Notify();
        try
        {
            desired = Model.AutoConnect && !Model.Managed;
            recoveryBlocked = true;
            var old = vault.LoadSmb(Model);
            if (old != null)
            {
                if (vault.Outstanding(Model)) throw new DriveException("Pending");
                if (await NativeSmb.IsOursAsync(Model,old))
                {
                    smb = old;
                    recoveryBlocked = false;
                    desired = true;
                    if (Model.Managed) StateChanged("Online"); else await EvaluateAsync(components);
                    return;
                }
                vault.ClearSmb(Model);
            }
            if (vault.Outstanding(Model))
            {
                var key = vault.LoadSession(Model) ?? throw new DriveException("Locked");
                worker = Control.Restore(key);
                if (worker != null)
                {
                    desired = true;
                    recoveryBlocked = false;
                    Watch();
                    await ObserveDavAsync();
                    if (UsesVfs && Model.Mode == ConnectionMode.Automatic) await EvaluateAsync(components);
                    return;
                }
                StateChanged("Error","WorkerLost");
            }
            recoveryBlocked = false;
            if (Model.Managed) return;
            if (Model.AutoConnect && skipNewConnection) { StateChanged("Error","BatchSkipped"); return; }
            if (Model.AutoConnect && !stoppingNow) await StartAsync(components);
        }
        catch (Exception e) { StateChanged("Error",DriveException.Classify(e)); }
        finally { Working = false; Notify(); }
    }

    private async Task StartAsync(Components components, bool retrying = false)
    {
        if (stoppingNow) throw new DriveException("Busy");
        StateChanged(retrying ? "Reconnecting" : "Connecting");
        WindowsHost.CheckFree(Model);
        bool pending = vault.Outstanding(Model);
        fallback = null;
        smbLoginFailed = false;
        preferLan = false;
        string? problem = null;
        if (RoutePolicy.MayUseSmb(Model,pending)) problem = await LocalNas.ProblemAsync(Model.Lan!);
        if (Model.Mode == ConnectionMode.Smb && problem != null) throw new DriveException(problem);
        var selected = RoutePolicy.Select(Model,problem == null,pending);
        if (selected == Transport.Smb)
        {
            try { await AttachSmbAsync(); return; }
            catch (DriveException e) when (!Live && Model.Mode == ConnectionMode.Automatic && RoutePolicy.CanFallback(e.Code))
            {
                problem = e.Code;
                smbLoginFailed = e.Code is "SmbConflict" or "SmbDenied";
                Vault.Log(e.Code,Model);
            }
        }
        if (Model.Mode == ConnectionMode.Automatic)
            fallback = pending ? "RecoverDav" : Model.ReadOnly ? "ReadOnlyDav"
                : problem == "LanIdentity" ? "RejectedNas" : problem is "SmbDenied" or "SmbShare" or "SmbConflict" or "SmbFailure"
                ? "FallbackDav" : null;
        await AttachDavAsync(components);
    }

    private async Task AttachSmbAsync()
    {
        if (stoppingNow) throw new DriveException("Busy");
        if (Live || vault.Outstanding(Model)) throw new DriveException("Pending");
        smb = await NativeSmb.ConnectAsync(Model);
        try { vault.SaveSmb(Model,smb); }
        catch
        {
            await NativeSmb.DisconnectAsync(Model,smb);
            smb = null;
            throw;
        }
        if (stoppingNow) { await DetachSmbAsync(); return; }
        activity = null;
        preferLan = false;
        unreachable = false;
        Vault.Log("SmbMounted",Model);
        StateChanged("Online");
    }

    private async Task DetachSmbAsync()
    {
        if (smb == null) return;
        await NativeSmb.DisconnectAsync(Model,smb);
        smb = null;
        ExplorerIcons.Set(Model.Letter, false);
        vault.ClearSmb(Model);
    }

    private async Task AttachDavAsync(Components components, string? tested = null)
    {
        if (stoppingNow) throw new DriveException("Busy");
        if (Live || Model.Mode == ConnectionMode.Smb) throw new DriveException("BadMode");
        if (!components.Ready) throw new DriveException(components.WebDavIssue ?? "NeedTools");
        var tool = components.Engine!;
        WindowsHost.CheckFree(Model);
        var masked = tested ?? await tool.TestAsync(Model);
        WindowsHost.CheckFree(Model);
        unreachable = false;
        RecheckNeeded = false;
        if (stoppingNow) throw new DriveException("Busy");
        var recovery = vault.Outstanding(Model);
        worker = await Control.StartAsync(tool,Model,masked,vault.Cache(Model));
        bool recorded = false;
        try
        {
            Watch();
            vault.SaveSession(Model,worker.Key);
            recorded = true;
            if (stoppingNow) { await ReleaseEmptyAsync(!recovery); return; }
            WindowsHost.CheckFree(Model);
            await worker.MountAsync(Model);
            for (int i=0; i<24 && !WindowsHost.Assigned(Model); i++) await Task.Delay(250);
            await ObserveDavAsync();
            if (Online) Vault.Log("DavMounted",Model);
        }
        catch (Exception e)
        {
            if (!recorded || e is DriveException { Code: "MountFailed" or "NoCmount" or "InUse" })
                await ReleaseEmptyAsync(!recovery && recorded);
            throw;
        }
    }

    private async Task ReleaseEmptyAsync(bool clear)
    {
        if (worker == null) return;
        await worker.QuitEmptyAsync(Model);
        worker.Dispose();
        worker = null;
        ExplorerIcons.Set(Model.Letter, false);
        preferLan = false;
        activity = null;
        if (clear) vault.ClearSession(Model);
    }

    private void UpdateTransfers(Snapshot value)
    {
        activity = value;
        Notify();
    }

    // This path never deletes a WebDAV session or cache. Keep the recovery marker even on success.
    public async Task<bool> ForceCloseAsync()
    {
        stoppingNow = true;
        desired = false;
        RetryAt = null;
        try
        {
            var active = worker;
            var lease = smb;
            if (active != null)
            {
                await active.StopOwnedAsync(vault.LoadSession(Model));
                Vault.Log("ForcedDavKeepCache", Model);
            }
            else if (lease != null)
            {
                if (vault.LoadSmb(Model) != lease) throw new DriveException("Ownership");
                await NativeSmb.DisconnectAsync(Model, lease, force:true);
                if (vault.LoadSmb(Model) == lease) vault.ClearSmb(Model);
                Vault.Log("ForcedSmb", Model);
            }
            else if (Working || recoveryBlocked) return false;
            return true;
        }
        catch (Exception error) { Vault.Log("Force_" + DriveException.Classify(error),Model); return false; }
    }

    private async Task StopAsync(Func<Task>? beforeSwitch = null)
    {
        StateChanged("Stopping");
        if (smb != null) await DetachSmbAsync();
        else if (worker != null)
        {
            if (worker.Exited)
            {
                worker.Dispose();
                worker = null;
                throw new DriveException("WorkerLost");
            }
            await worker.VerifyAsync();
            if (await worker.FindPointAsync(Model) == null)
            {
                await ReleaseEmptyAsync(false);
                throw new DriveException("WorkerLost");
            }
            await worker.UnmountAsync(Model, UpdateTransfers,beforeSwitch);
            await ReleaseEmptyAsync(true);
        }
        StateChanged("Offline");
    }

    private async Task ObserveDavAsync(bool probe = false, bool manual = false)
    {
        if (worker == null) return;
        if (worker.Exited)
        {
            worker.Dispose();
            worker = null;
            activity = null;
            preferLan = false;
            StateChanged("Error","WorkerLost");
            return;
        }
        await worker.VerifyAsync();
        if (await worker.FindPointAsync(Model) == null)
        {
            await ReleaseEmptyAsync(false);
            StateChanged("Error","WorkerLost");
            return;
        }
        if (!WindowsHost.Assigned(Model)) throw new DriveException("MountFailed");
        var next = await worker.ReadActivityAsync();
        if (probe && next.Idle && (manual || DateTimeOffset.UtcNow - lastProbe > TimeSpan.FromSeconds(60)))
        {
            RecheckNeeded = false;
            lastProbe = DateTimeOffset.UtcNow;
            try { unreachable = !await worker.ProbeAsync(Model); }
            catch { unreachable = true; }
        }
        string state = unreachable ? "Unreachable" : "Online";
        if (next != activity || phase != state || reason != null)
        {
            activity = next;
            StateChanged(state);
        }
    }

    private async Task EvaluateAsync(Components components)
    {
        if (Model.Role == GroupRole.Local && smb != null)
        {
            if (!await NativeSmb.IsOursAsync(Model,smb))
            {
                smb = null;
                vault.ClearSmb(Model);
                StateChanged("Error","WorkerLost");
            }
            return;
        }
        if (!Live || Model.Managed || Model.Mode == ConnectionMode.WebDav || Model.ReadOnly) return;
        var problem = await LocalNas.ProblemAsync(Model.Lan!);
        if (smb != null)
        {
            if (!await NativeSmb.IsOursAsync(Model,smb))
            {
                smb = null;
                vault.ClearSmb(Model);
                if (Model.Mode == ConnectionMode.Automatic && problem != null && desired && !stoppingNow
                    && !vault.Outstanding(Model))
                {
                    StateChanged("Switching");
                    await AttachDavAsync(components);
                    return;
                }
                StateChanged("Error","WorkerLost");
                return;
            }
            if (problem == null) { StateChanged("Online"); return; }
            // On a different network, do not leave a writable route to an unverified host.
            // WNetCancelConnection2(false) refuses to detach in-use mappings.
            if (vault.Outstanding(Model)) throw new DriveException("Pending");
            var trusted = problem is "LanOffline" or "LanArp";
            string? tested = null;
            if (desired && trusted && Model.Mode == ConnectionMode.Automatic && components.Ready)
                tested = await components.Engine!.TestAsync(Model);
            StateChanged("Switching");
            await DetachSmbAsync();
            if (!desired) { StateChanged("Offline"); return; }
            if (Model.Mode == ConnectionMode.Smb) throw new DriveException(problem);
            fallback = problem == "LanIdentity" ? "RejectedNas" : null;
            await AttachDavAsync(components,tested);
            return;
        }
        if (worker != null && Model.Mode == ConnectionMode.Automatic)
        {
            preferLan = desired && problem == null;
            if (preferLan) fallback = null;
            if (problem == "LanIdentity") fallback = "RejectedNas";
            Notify();
        }
    }

    public async Task PollAsync(Components components, bool probe = false, bool manual = false)
    {
        if (!Live || Working || !serial.Wait(0)) return;
        bool prior = NeedsApproval;
        bool evaluate = ReevaluateNeeded || manual;
        ReevaluateNeeded = false;
        if (evaluate) { Working = true; Notify(); }
        try
        {
            // On returning home an external hostname may be unreachable. Check the LAN before
            // issuing a remote probe, but still sample the local VFS and require idle approval.
            bool returning = evaluate && worker != null && Model.Mode == ConnectionMode.Automatic && !Model.ReadOnly;
            if (returning) await EvaluateAsync(components);
            if (worker != null) await ObserveDavAsync(probe && !preferLan,manual);
            if (evaluate && !returning) await EvaluateAsync(components);
        }
        catch (Exception e)
        {
            if (UsesVfs) activity = null;
            StateChanged("Error",DriveException.Classify(e));
        }
        finally
        {
            if (evaluate) { Working = false; Notify(); }
            serial.Release();
            if (!prior && NeedsApproval) ApprovalReady?.Invoke(this);
        }
    }

    // Called only after the user confirms that open programs have closed their documents.
    public async Task<bool> ApproveAsync(Components components, SwitchBatch batch)
    {
        if (!NeedsApproval || stoppingNow) return false;
        Working = true;
        Notify();
        bool entered = false;
        await serial.WaitAsync();
        try
        {
            if (worker == null || Model.Mode != ConnectionMode.Automatic || !preferLan || stoppingNow)
                throw new DriveException("Busy");
            smbLoginFailed = false;
            await worker.VerifyAsync();
            activity = await worker.ReadActivityAsync();
            if (RoutePolicy.Plan(Transport.WebDav,Transport.Smb,activity,true) != SwitchAction.Change)
                throw new DriveException("Busy");
            StateChanged("Switching");
            await worker.UnmountAsync(Model, UpdateTransfers, async () =>
            {
                await batch.EnterAsync();
                entered = true;
                if (stoppingNow || !desired) throw new DriveException("Busy");
                var issue = await LocalNas.ProblemAsync(Model.Lan!);
                if (issue != null) { preferLan = false; throw new DriveException(issue); }
                if (stoppingNow) throw new DriveException("Busy");
            });
            await ReleaseEmptyAsync(true);
            await StartAsync(components);
            return Online;
        }
        catch (Exception e) { StateChanged("Error",DriveException.Classify(e)); return false; }
        finally
        {
            if (entered) batch.Leave(smbLoginFailed || StopBatch || stoppingNow);
            Working = false; serial.Release(); Notify();
        }
    }

    public async Task<bool> SetConnectedAsync(Components components, bool connect, Func<Task>? beforeSwitch = null)
    {
        if (Live == connect) return !connect || Online;
        return await ToggleAsync(components,false,beforeSwitch);
    }

    public async Task<bool> ToggleAsync(Components components, bool retrying = false, Func<Task>? beforeSwitch = null)
    {
        if (!CanToggle) return false;
        bool wasLive = Live;
        desired = !wasLive;
        RetryAt = null;
        if (!retrying) attempts = 0;
        Working = true;
        Notify();
        await serial.WaitAsync();
        try
        {
            if (!wasLive) await StartAsync(components,retrying);
            else await StopAsync(beforeSwitch);
            return wasLive ? !Live : Online;
        }
        catch (Exception e) { StateChanged("Error",DriveException.Classify(e)); return false; }
        finally { Working = false; serial.Release(); Notify(); }
    }
}
