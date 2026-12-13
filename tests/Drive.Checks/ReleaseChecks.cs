using System.Text.Json;
using Drive.Core;

internal static class ReleaseChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        var signals=new RefreshSignals();
        check(!signals.Pending && !signals.Start(false),"quiet tray has no queued polling");
        signals.WorkerExited();
        signals.WorkerExited();
        check(signals.Pending && !signals.Start(true) && signals.Pending,"do not lose exit while a mount is busy");
        check(!signals.Start(false) && !signals.Pending,"worker follow-up does not manufacture a network change");
        signals.NetworkChanged();
        signals.WorkerExited();
        check(signals.Start(true) && signals.Pending && !signals.Start(false) && !signals.Pending,
            "coalesce network requests while preserving worker wakeup");
        signals.NetworkChanged();
        signals.NetworkChanged();
        check(signals.Start(false) && !signals.Start(false),"network update delivered once");

        var idle=new Activity(0,0,0,false,0);
        async Task<string> CheckFinal(string? current,Activity snapshot)
        {
            try
            {
                await ShutdownPolicy.FinalCheckAsync("Z:",()=>Task.FromResult(current),()=>Task.FromResult(snapshot));
                return "ok";
            }
            catch (DriveException ex) { return ex.Code; }
        }
        check(await CheckFinal("Z:",idle)=="ok","unchanged idle mount can release");
        check(await CheckFinal(null,idle)=="Ownership" && await CheckFinal("X:",idle)=="Ownership",
            "lost or swapped mount blocks release after idle check");
        check(await CheckFinal("Z:",idle with {Queued=1})=="ActiveTransfer","new queued upload blocks release");
        check(await CheckFinal("Z:",idle with {Uploading=1})=="ActiveTransfer","new write in progress blocks release");
        check(await CheckFinal("Z:",idle with {Transfers=1})=="ActiveTransfer","new transfer blocks release");
        check(await CheckFinal("Z:",idle with {Errors=1})=="CacheError" &&
              await CheckFinal("Z:",idle with {Full=true})=="CacheError","last-moment cache fault blocks release");
        foreach (long value in new long[]{-1L,long.MaxValue})
        {
            var vfs=JsonSerializer.SerializeToElement(new{diskCache=new{uploadsQueued=value,uploadsInProgress=0,
                erroredFiles=0,outOfSpace=false}});
            try { Activity.Parse(vfs,JsonSerializer.SerializeToElement(new{})); throw new Exception("bad transfer statistics"); }
            catch(DriveException e){check(e.Code=="UnknownTransfers","invalid transfer counter handled conservatively");}
        }
        var entry=new object();
        object first=new string('a',1);
        object active=first;
        var plan=new DisconnectPlan<object>([entry],_=>active);
        active=new string('a',1);
        check(active.Equals(first) && !plan.Matches([entry]),"single disconnect cannot reuse an earlier approval");
        bool touched=false;
        check((await plan.ReleaseAsync(_=>{touched=true;return Task.FromResult(true);})).Length==1 && !touched,
            "normal exit preserves a replacement session");
    }
}
