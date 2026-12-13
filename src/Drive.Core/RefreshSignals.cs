namespace Drive.Core;

// UI-thread only. A worker exit must survive a busy command without simulating
// a network change or triggering extra authentication attempts.
public sealed class RefreshSignals
{
    private bool network, worker;
    public void NetworkChanged() => network=true;
    public void WorkerExited() => worker=true;
    public bool Pending => network || worker;
    public bool Start(bool workerBusy)
    {
        bool evaluate=network;
        network=false;
        if (!workerBusy) worker=false;
        return evaluate;
    }
}
