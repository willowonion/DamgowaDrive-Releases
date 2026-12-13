namespace Drive.Core;

// A view can be recreated from the dashboard. A transfer or session is never part
// of this policy. A hidden popup is kept briefly to make repeated clicks quick.
public sealed class TrayIdle(bool arm64)
{
    public TimeSpan Grace { get; }=TimeSpan.FromSeconds(arm64 ? 12 : 25);
    private long? lastCollection;
    private bool requested;
    public void ReleasedView() => requested=true;
    public bool Collect(long now,bool trayOnly,bool busy)
    {
        if (!requested || !trayOnly || busy) return false;
        if (lastCollection.HasValue && now-lastCollection.Value<90000) return false;
        requested=false;
        lastCollection=now;
        return true;
    }
}
