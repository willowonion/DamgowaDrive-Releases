namespace Drive.Core;

public enum BatchAction { ConnectAll, DisconnectAll, ConnectPicked }

public static class DriveBatch
{
    // A failed or incomplete mount can still hold a live SMB lease / WebDAV worker.
    // Keep disconnect available until all the actual sessions are gone.
    public static BatchAction Next(bool anyLive,int picked = 0) =>
        picked > 0 ? BatchAction.ConnectPicked :
        anyLive ? BatchAction.DisconnectAll : BatchAction.ConnectAll;
}

// Capture the actual session objects, not just letters. A drive with the same
// name can have a new lease after a network change while the prompt is open.
public sealed class DisconnectPlan<T> where T : class
{
    private readonly Func<T,object?> session;
    private readonly object?[] leases;
    public T[] Targets { get; }

    public DisconnectPlan(IEnumerable<T> drives,Func<T,object?> session)
    {
        this.session=session;
        Targets=drives.Where(d=>session(d)!=null).Distinct<T>(ReferenceEqualityComparer.Instance).ToArray();
        leases=Targets.Select(session).ToArray();
    }

    public bool Matches(IEnumerable<T> drives) =>
        Targets.Length>0 && OverlaySelection.SameTargets(Targets,drives.Where(d=>session(d)!=null)) &&
        leases.SequenceEqual(Targets.Select(session),ReferenceEqualityComparer.Instance);

    public async Task<T[]> ReleaseAsync(Func<T,Task<bool>> release)
    {
        async Task<bool> Stop(T drive,int index)
        {
            if (!ReferenceEquals(session(drive),leases[index])) return false;
            return await release(drive) && session(drive)==null;
        }
        var released=await Task.WhenAll(Targets.Select(Stop));
        return Targets.Where((_,i)=>!released[i]).ToArray();
    }
}
