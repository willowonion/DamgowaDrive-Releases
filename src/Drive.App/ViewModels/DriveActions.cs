using static Drive.App.Services.Strings;

namespace Drive.App.ViewModels;

// Both surfaces use the same commands. Each owns its own prompts and error reporting.
internal sealed class DriveActions(Dashboard dashboard,Func<bool> enabled,
    Func<string,string,Task<bool>> ask,Action<string> report,Action setup,Action<DriveVm>? focus = null)
{
    private bool Ready => enabled() && dashboard.Ready;
    private bool Available(DriveVm d) => Ready && dashboard.Displayed.Contains(d);
    internal static string Issues(IEnumerable<DriveVm> rows)
    {
        var list=rows.Select(d=>d.ExitDetail).ToArray();
        return string.Join(Environment.NewLine,list.Take(6)) + (list.Length > 6 ? $"\n… +{list.Length-6}" : "");
    }
    private void Fail(Exception error) => report(Get(DriveException.Classify(error)));

    public bool Open(DriveVm item)
    {
        if (!Available(item) || !item.CanOpen) return false;
        try { WindowsHost.OpenDrive(item.Model); return true; }
        catch (Exception error) { Fail(error); return false; }
    }

    public async Task RunBatch(BatchAction action)
    {
        if (!Ready) return;
        if (action==BatchAction.ConnectPicked) { await ConnectMany(true); return; }
        if (action!=dashboard.AllMode || !dashboard.CanToggleAll)
        { report(Get("TrayChanged")); return; }
        if (action==BatchAction.ConnectAll) { await ConnectMany(); return; }
        var plan=new DisconnectPlan<DriveVm>(dashboard.Drives,d=>d.Session);
        if (plan.Targets.Length==0) return;
        string points=string.Join("   ",plan.Targets.Select(d=>d.Model.Point));
        var message=Format("DisconnectAllConfirm",plan.Targets.Length)+"\n\n"+points;
        if (!await ask(message,Get("DisconnectAll"))) return;
        if (!Ready || !dashboard.CanToggleAll || !plan.Matches(dashboard.Drives))
        { report(Get("TrayChanged")); return; }
        try
        {
            var errors=await dashboard.DisconnectAllAsync(plan);
            if (errors.Length>0) report(Issues(errors));
        }
        catch (Exception error) { Fail(error); }
    }

    public async Task ConnectMany(bool pickedOnly = false)
    {
        if (!Ready) return;
        var selected = OverlaySelection.Targets(dashboard.Displayed,pickedOnly,d=>d.QuickPick,d=>d.CanPick);
        if (selected.Length != 0) await Change(selected,true);
    }

    public async Task Toggle(DriveVm item)
    {
        if (!Available(item) || !item.CanToggle) return;
        if (!item.Live) { await Change([item],true); return; }
        var approved=new DisconnectPlan<DriveVm>([item], d=>d.Session);
        bool web = item.UsesVfs;
        string question = item.Model.Point + "   " + item.DisplayLabel + "\n\n" +
            Get(web ? "DisconnectConfirm" : "DisconnectSmb");
        if (!await ask(question,Get("Disconnect"))) return;
        if (!Available(item) || !item.CanToggle || !approved.Matches([item]) || item.UsesVfs != web)
        { report(Get("TrayChanged")); return; }
        await Change([item],false);
    }

    private async Task Change(DriveVm[] selection,bool connect)
    {
        try
        {
            var errors=connect ? await dashboard.ConnectAsync(selection) : await dashboard.DisconnectAsync(selection);
            if (connect)
                foreach (var d in selection.Where(d=>!errors.Contains(d))) d.QuickPick=false;
            // Offer setup once for the whole explicit request. Successful local SMB,
            // unrelated failures and the background reconnect path need no setup window.
            if (connect && Ready && dashboard.Components.WebDavIssue=="MissingWinFsp" &&
                errors.Any(d=>d.LastError=="MissingWinFsp"))
            {
                var unrelated=errors.Where(d=>d.LastError!="MissingWinFsp").ToArray();
                setup();
                if (unrelated.Length>0) report(Issues(unrelated));
            }
            else if (errors.Length>0) report(Issues(errors));
            if (connect && selection.Length==1 && selection[0].Model.NasId is Guid id &&
                !dashboard.Displayed.Contains(selection[0]) &&
                dashboard.Displayed.FirstOrDefault(d=>d.Model.NasId==id) is DriveVm current)
                focus?.Invoke(current);
        }
        catch (Exception e) { Fail(e); }
    }

    public async Task Approve(DriveVm item)
    {
        if (!Available(item) || !item.NeedsApproval) return;
        try
        {
            bool root=item.Model.Role==GroupRole.Root;
            DriveVm[] Targets() => root ? dashboard.ReturnTargets(item) : dashboard.PendingSwitch(item);
            var targets=Targets();
            var sessions=new DisconnectPlan<DriveVm>(root ? [item] : targets,d=>d.Session);
            if (targets.Length==0) return;
            string list=string.Join(Environment.NewLine,targets.Select(d=>d.Model.Point+"   "+d.DisplayLabel));
            string question=Get(root ? "ConfirmRootReturn" : targets.Length==1 ? "ConfirmSwitch" : "ConfirmGroupSwitch");
            if (!await ask(question+"\n\n"+list,Get("TraySwitch"))) return;
            if (!Available(item) || !item.NeedsApproval || !OverlaySelection.SameTargets(targets,Targets())
                || !sessions.Matches(root ? [item] : targets))
            { report(Get("TrayChanged")); return; }
            if (root)
            {
                var errors=await dashboard.ReturnAsync(item);
                if (errors.Length>0) report(Issues(errors));
                if (!item.Live && targets.FirstOrDefault(dashboard.Displayed.Contains) is DriveVm current)
                    focus?.Invoke(current);
                return;
            }
            using var batch = new SwitchBatch();
            var results = await Task.WhenAll(targets.Select(d=>d.ApproveAsync(dashboard.Components,batch)));
            var issues = targets.Where((d,i)=>!results[i] || !d.IsSmb).ToArray();
            if (issues.Length>0) report(Issues(issues));
        }
        catch (Exception e) { Fail(e); }
    }
}
