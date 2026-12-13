using System.Text.Json;
using Drive.Core;

internal static class UnifiedChecks
{
    private sealed class Fake(Profile p) : IRouteDrive
    {
        public Profile Model { get; } = p;
        public bool Live { get; set; }
        public bool CanToggle { get; set; } = true;
        public bool StopBatch => LastError is "SmbDenied" or "Auth";
        public bool PendingWeb { get; set; }
        public bool NeedsApproval => Live && idle && offer;
        public bool idle = true;
        private bool offer;
        public string? LastError { get; set; }
        public void OfferReturn(bool available) => offer=available;
        public void SkipBatch() => LastError="BatchSkipped";
    }

    public static async Task Run(Profile existing,Action<bool,string> check)
    {
        var group=new SmbNas(Guid.NewGuid(),"Home NAS","192.168.0.10",Guid.NewGuid(),"02DDBBCCA817",
            "demo","test-only-secret-06",false,true,
            [new(Guid.NewGuid(),"Backup",'Y'),new(Guid.NewGuid(),"Drama",'W'),new(Guid.NewGuid(),"Media",'U'),
             new(Guid.NewGuid(),"Video",'V'),new(Guid.NewGuid(),"skip",null)],
             GroupDav.Create("example.org",443,"/"),new RootDrive(Guid.NewGuid(),'X'));
        var config=new Settings([existing]).ReplaceServer(null,group);
        var list=config.Expand().Skip(1).ToArray();
        check(config.Expand()[0]==existing && list.Length==5,"keep existing Z and add four local letters plus one root reservation");
        check(list.Count(p=>p.Mode==ConnectionMode.WebDav)==1 && list[0].Folder=="/" && list[0].Role==GroupRole.Root &&
            list[0].Point=="X:" && list[0].Lan==null,"only one WebDAV root, without any share suffix");
        check(list.Skip(1).All(p=>p.Role==GroupRole.Local && p.Mode==ConnectionMode.Smb && p.Host==""
            && p.Lan!.Share==p.Name),"selected local rows are native SMB only");
        check(list.All(p=>p.Name!="skip") && config.Servers[0].Shares.Count==5,"disabled share remains only in preferences");
        var json=JsonSerializer.Serialize(config);
        check(json.Split(group.Password).Length==2 && JsonSerializer.Deserialize<Settings>(json)!.Expand().SequenceEqual(config.Expand()),
            "unified layout and single credential round trip");
        var old=group with { RootDrive=null };
        string v05=JsonSerializer.Serialize(new Settings([existing],SmbServers:[old])).Replace(",\"RootDrive\":null","");
        check(JsonSerializer.Deserialize<Settings>(v05)!.Expand().Skip(1).All(p=>!p.Managed && p.Mode==ConnectionMode.Automatic),
            "0.5 data stays on the original per-share mode");
        var changed=(group with { WebDav=GroupDav.Create("example.org",443,"/new/") }).IsolateChangedTargets(group);
        check(changed.RootDrive!.Id!=group.RootDrive!.Id && changed.RootProfile().Folder=="/new/" &&
            changed.Shares.SequenceEqual(group.Shares),"changing parent path isolates root cache, preserving SMB targets");
        check((group with { Password="another" }).IsolateChangedTargets(group).RootDrive==group.RootDrive,
            "password update reuses unchanged root identity");
        void Reject(SmbNas invalid,string code,string label)
        {
            try { config.ReplaceServer(group.Id,invalid); }
            catch (DriveException ex) { check(ex.Code==code,label); return; }
            throw new Exception("Unexpected group acceptance "+label);
        }
        Reject(group with { RootDrive=group.RootDrive with { Letter='Y' } },"RootCollision","disallow overlapping root and share letters");
        Reject(group with { RootDrive=group.RootDrive with { Letter='Z' } },"Duplicate","root cannot take standalone drive letter");
        Reject(group with { RootDrive=group.RootDrive with { Id=existing.Id } },"Duplicate","root cannot borrow standalone cache");
        Reject(group with { WebDav=null },"BadMode","no root without WebDAV endpoint");
        Reject(group with { Shares=[group.Shares.Last()] },"PickLocal","require at least one enabled SMB folder");
        Reject(group with { RootDrive=group.RootDrive with { Letter='C' } },"BadLetter","reject system root drive letter");

        var rows=list.Select(p=>new Fake(p)).ToArray();
        var root=rows[0];
        bool home=true;
        string? deny=null;
        var actions=new List<string>();
        Task<bool> Apply(Fake d,bool enable,bool approved)
        {
            if (enable==d.Live) throw new Exception("redundant connection request");
            if (enable && rows.Any(other=>other.Live && other.Model.Role!=d.Model.Role)) throw new Exception("overlap");
            if (approved && (!home || d!=root || !root.NeedsApproval)) throw new Exception("unverified release");
            actions.Add((enable ? "+" : "-")+d.Model.Letter);
            if ((deny=="SmbBusy" && !enable) || (deny=="ActiveTransfer" && d==root && !enable) ||
                ((deny=="Auth" || deny=="SmbDenied" || deny=="SmbShare") && enable && d!=root))
            {
                d.LastError=deny;
                return Task.FromResult(false);
            }
            d.Live=enable;
            if (d==root) d.PendingWeb=enable;
            d.LastError=null;
            return Task.FromResult(true);
        }
        var route=new UnifiedRoute<Fake>(rows,()=>Task.FromResult(home),Apply);
        route.Restore(true);
        check(!route.Requested && !route.Visible(root) && route.Local.All(route.Visible),"manual start displays local choices without connecting");
        await route.ConnectAsync([rows[1],rows[3],rows[1]]);
        check(actions.SequenceEqual(["+Y","+U"]) && !root.Live,"quick pick connects selected shares exactly once");
        await route.ConnectAsync([rows[1]]);
        check(actions.Count==2,"connect all never toggles an existing connection off");
        home=false;
        await route.ReconcileAsync();
        check(actions.SequenceEqual(["+Y","+U","-Y","-U","+X"]) && rows.Count(x=>x.Live)==1 && root.Live,
            "outside switch releases selected shares before a single root mount");
        check(route.Visible(root) && !route.Local.Any(route.Visible),"outside list collapses to one drive");
        await route.ReconcileAsync();
        check(actions.Count==5,"duplicate network events do not remount the root");
        home=true; root.idle=false;
        await route.ReconcileAsync(true);
        check(root.Live && !root.NeedsApproval && actions.Count==5,"an active transfer blocks premature return");
        root.idle=true;
        await route.ReconcileAsync();
        check(root.Live && root.NeedsApproval && actions.Count==5,"wait for one confirmation before returning to native SMB");
        await route.ReconcileAsync(true);
        check(actions.TakeLast(3).SequenceEqual(["-X","+Y","+U"]) && !root.Live,"return restores only the chosen SMB subset");
        await route.ConnectAsync(rows.Skip(1));
        check(actions.TakeLast(2).SequenceEqual(["+W","+V"]) && route.Local.All(d=>d.Live),"connect all fills gaps only");
        await route.DisconnectAsync([rows[3]]);
        home=false;
        deny="SmbBusy";
        var busy=await route.ReconcileAsync();
        check(!root.Live && busy.Length==3 && route.RetryAt!=null,"busy native mapping blocks dual access and schedules a retry");
        deny=null;
        await route.ReconcileAsync();
        check(root.Live && !rows[3].Live,"one root mount after busy state clears");
        deny="ActiveTransfer";
        var failure=await route.DisconnectAsync([root]);
        check(failure.Length==1 && route.Requested && root.Live,"failed root disconnect retains selection");
        deny=null;
        home=true;
        await route.ReconcileAsync(true);
        check(!rows[3].Live && route.Local.Count(x=>x.Live)==3,"manually disconnected local drive stays disconnected");
        await route.DisconnectAsync(rows);
        check(!route.Requested && rows.All(x=>!x.Live) && !route.Due(true,DateTimeOffset.UtcNow),"explicit disconnect cancels automatic return");
        home=false;
        await route.ConnectAsync(rows);
        check(root.Live && route.Local.All(route.HasIntent),"away startup creates only one active drive");
        await route.DisconnectAsync([root]);
        root.PendingWeb=true;
        home=true;
        await route.ConnectAsync([rows[1]]);
        check(root.Live && !route.Local.Any(x=>x.Live) && root.NeedsApproval,"queued DAV recovery takes priority even at home");
        await route.DisconnectAsync([root]);
        deny="SmbDenied";
        int n=actions.Count;
        await route.ConnectAsync(rows);
        check(actions.Count==n+1 && rows[2].LastError=="BatchSkipped" && !root.Live,"authentication failure prevents repeated logins");
        deny="SmbShare";
        await route.ConnectAsync(rows);
        check(root.Live && !route.Local.Any(d=>d.Live),"use one root when no share is available");
        deny=null;
        await route.DisconnectAsync(rows);
        var fromOutside=new Fake(existing);
        try { await route.ConnectAsync([fromOutside]); throw new Exception("cross NAS selection"); }
        catch (DriveException ex) { check(ex.Code=="BadMode","a selection cannot alter a different NAS"); }
        // Reproduce a global release with just one connected WebDAV root.
        home=false;
        await route.ConnectAsync([rows[1],rows[3]]);
        var remotePlan=new DisconnectPlan<Fake>(rows,d=>d.Live ? d : null);
        check(remotePlan.Targets.SequenceEqual([root]),"global release counts only the actual remote root");
        var remoteErrors=await remotePlan.ReleaseAsync(d=>Apply(d,false,false));
        route.EndRequests();
        check(remoteErrors.Length==0 && !route.Remote && !route.Requested && route.Local.All(route.Visible),
            "after root release all SMB choices are available again");
        home=true;
        await route.ConnectAsync([rows[1],rows[3]]);
        deny="SmbBusy";
        home=false;
        await route.ReconcileAsync();
        check(route.RetryAt!=null && route.Requested,"busy local folders can have a network retry queued");
        route.EndRequests();
        check(!route.Requested && route.RetryAt==null && !route.Due(true,DateTimeOffset.MaxValue)
            && rows[1].Live && rows[3].Live,"global stop cancels retry without forcing busy mounts");
        deny=null;
        var localPlan=new DisconnectPlan<Fake>(rows,d=>d.Live ? d : null);
        await localPlan.ReleaseAsync(d=>Apply(d,false,false));
        route.EndRequests();
        await route.ReconcileAsync();
        check(!rows.Any(d=>d.Live),"no WebDAV fallback after successful explicit global stop");
        await DriveBatchChecks.Run(check);
        await OverlayChecks.Run(config,check);
    }
}
