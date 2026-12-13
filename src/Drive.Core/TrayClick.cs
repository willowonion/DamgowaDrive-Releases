namespace Drive.Core;

public enum TrayCommand { None, Open, Close }

public static class TrayClick
{
    // NotifyIcon raises MouseClick with a zero click count in the shipped runtime.
    // The event already represents a single click. Only the button matters.
    public static TrayCommand Decide(bool left,bool available,bool visible,bool justDismissed)
    {
        if (!left || !available) return TrayCommand.None;
        if (visible) return TrayCommand.Close;
        return justDismissed ? TrayCommand.None : TrayCommand.Open;
    }

    public static bool SameDismissal(long elapsed,int dx,int dy) =>
        elapsed is >=0 and <350 && Math.Abs(dx)<=14 && Math.Abs(dy)<=14;
}
