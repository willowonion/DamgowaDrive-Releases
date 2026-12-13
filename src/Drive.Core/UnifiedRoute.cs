namespace Drive.Core;

public enum GroupRole { None, Root, Local }

public interface IRouteDrive
{
    Profile Model { get; }
    bool Live { get; }
    bool CanToggle { get; }
    bool StopBatch { get; }
    bool PendingWeb { get; }
    bool NeedsApproval { get; }
    string? LastError { get; }
    void OfferReturn(bool available);
    void SkipBatch();
}

// A one-to-many switch has one owner. It never consults a child WebDAV URL.
// The selected local shares survive a network change, but a manual disconnect cancels intent.
public sealed class UnifiedRoute<T> where T : class, IRouteDrive
{
    private readonly Func<Task<bool>> onLan;
    private readonly Func<T,bool,bool,Task<bool>> change;
    private readonly HashSet<Guid> wanted = [];
    public T Root { get; }
    public T[] Local { get; }
    public bool Busy { get; private set; }
    public bool Remote { get; private set; }
    public bool Requested => wanted.Count != 0;
    public bool HasIntent(T d) => d == Root ? Requested : wanted.Contains(d.Model.Id);
    public bool Visible(T d) => d.Live || (d == Root ? Remote : !Remote);
    public DateTimeOffset? RetryAt { get; private set; }
    private int attempts;

    public UnifiedRoute(IEnumerable<T> rows, Func<Task<bool>> onLan, Func<T,bool,bool,Task<bool>> change)
    {
        var all = rows.ToArray();
        Root = all.Single(x => x.Model.Role == GroupRole.Root);
        Local = all.Where(x => x.Model.Role == GroupRole.Local).ToArray();
        if (Local.Length == 0 || all.Length != Local.Length + 1 ||
            all.Any(x => x.Model.NasId != Root.Model.NasId)) throw new DriveException("BadMode");
        this.onLan = onLan;
        this.change = change;
    }

    public void Restore(bool start, IEnumerable<Guid>? retain = null)
    {
        if (retain != null) wanted.UnionWith(Local.Where(x => retain.Contains(x.Model.Id)).Select(x => x.Model.Id));
        if ((start && Root.Model.AutoConnect) || (Root.Live && !Requested))
            wanted.UnionWith(Local.Select(x => x.Model.Id));
        else wanted.UnionWith(Local.Where(x => x.Live).Select(x => x.Model.Id));
        Remote = Root.Live || (Root.PendingWeb && !Local.Any(x => x.Live));
    }

    public bool Due(bool networkEvent, DateTimeOffset now) => !Busy && Requested &&
        ((networkEvent && (Root.Model.AutoReconnect || Root.Live || Local.Any(d => d.Live))) ||
        (RetryAt.HasValue && RetryAt.Value <= now) ||
        (Root.Model.AutoReconnect && Remote && !Root.Live && Root.LastError == "WorkerLost" && RetryAt == null && attempts == 0));

    public async Task<T[]> ConnectAsync(IEnumerable<T> picked)
    {
        if (Busy) throw new DriveException("Busy");
        var selection = picked.Distinct().ToArray();
        if (selection.Any(x => x != Root && !Local.Contains(x))) throw new DriveException("BadMode");
        if (selection.Contains(Root) && !Requested) wanted.UnionWith(Local.Select(d=>d.Model.Id));
        wanted.UnionWith(selection.Where(d => d != Root).Select(d=>d.Model.Id));
        attempts = 0;
        return await ReconcileAsync();
    }

    // A global manual stop also cancels offline members waiting for a retry.
    // A blocked drive remains visible for the next safe disconnect attempt.
    public void EndRequests()
    {
        if (Busy) throw new DriveException("Busy");
        wanted.Clear();
        RetryAt=null;
        attempts=0;
        Remote=Root.Live;
        Root.OfferReturn(false);
    }

    public async Task<T[]> DisconnectAsync(IEnumerable<T> picked)
    {
        if (Busy) throw new DriveException("Busy");
        var selection = picked.Distinct().ToArray();
        if (selection.Any(x => x != Root && !Local.Contains(x))) throw new DriveException("BadMode");
        Busy = true;
        try
        {
            var errors = new List<T>();
            bool all = selection.Contains(Root);
            if (all && Root.Live && (!Root.CanToggle || !await change(Root,false,false))) return [Root];
            foreach (var d in (all ? Local : selection))
            {
                if (d.Live && (!d.CanToggle || !await change(d,false,false))) { errors.Add(d); continue; }
                wanted.Remove(d.Model.Id);
            }
            if (all && errors.Count == 0) { wanted.Clear(); Root.OfferReturn(false); }
            if (!Requested) RetryAt = null;
            Remote = Root.Live;
            return errors.ToArray();
        }
        finally { Busy=false; }
    }

    public async Task<T[]> ReconcileAsync(bool approved=false)
    {
        if (Busy) throw new DriveException("Busy");
        if (!Requested) return [];
        Busy = true;
        RetryAt = null;
        var errors = new List<T>();
        try
        {
            bool local = await onLan();
            // A recorded but stopped DAV job may contain deferred writes and takes priority.
            if (Root.Live)
            {
                Remote = true;
                Root.OfferReturn(local);
                if (!local || !approved) return [];
                if (!Root.NeedsApproval || !Root.CanToggle || !await change(Root,false,true))
                { errors.Add(Root); return errors.ToArray(); }
                Root.OfferReturn(false);
                local = await onLan();
            }
            if (!local || Root.PendingWeb)
            {
                // Windows must release every local mapping before the root can be exposed.
                foreach (var d in Local.Where(x => x.Live))
                    if (!d.CanToggle || !await change(d,false,false)) errors.Add(d);
                if (errors.Count != 0) { Remote=false; return errors.ToArray(); }
                Remote=true;
                if (!Root.CanToggle || !await change(Root,true,false)) errors.Add(Root);
                if (Root.Live) Root.OfferReturn(local);
                return errors.ToArray();
            }
            Remote = false;
            bool stop = false;
            foreach (var d in Local.Where(x => HasIntent(x) && !x.Live))
            {
                if (stop) { d.SkipBatch(); errors.Add(d); continue; }
                if (!d.CanToggle || !await change(d,true,false))
                {
                    errors.Add(d);
                    stop = d.StopBatch;
                }
            }
            // A partial SMB set must never overlap a second writable view of these files.
            // If every local share is unavailable, offer the one verified HTTPS root.
            if (!Local.Any(d=>d.Live) && errors.Count != 0 &&
                errors.All(d => d.LastError != null && RoutePolicy.CanFallback(d.LastError)
                    && d.LastError != "SmbDenied"))
            {
                Remote = true;
                errors.Clear();
                if (!Root.CanToggle || !await change(Root,true,false)) errors.Add(Root);
            }
            return errors.ToArray();
        }
        finally
        {
            Busy = false;
            if (errors.Count == 0) attempts=0;
            else if (Requested && Root.Model.AutoReconnect &&
                errors.All(d=>RecoveryPolicy.Transient(d.LastError) || d.LastError=="SmbBusy") &&
                RecoveryPolicy.Backoff(attempts++,false) is TimeSpan delay)
                RetryAt=DateTimeOffset.UtcNow+delay;
        }
    }
}
