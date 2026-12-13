using Drive.Core;

internal static class DriveBatchChecks
{
    private sealed class Row(string name,object? lease)
    {
        public string Name { get; }=name;
        public object? Session=lease;
    }

    public static async Task Run(Action<bool,string> check)
    {
        var rows=new[] { new Row("Z",null),new Row("Y",null),new Row("X",null) };
        DisconnectPlan<Row> Snapshot() => new(rows,d=>d.Session);
        BatchAction Next(int selected=0) => DriveBatch.Next(rows.Any(d=>d.Session!=null),selected);

        check(Next()==BatchAction.ConnectAll && !Snapshot().Matches(rows),"offline batch offers connect all only");
        check(Next(2)==BatchAction.ConnectPicked,"explicit selection takes priority when offline");
        foreach (var row in rows) row.Session=new object();
        check(Next()==BatchAction.DisconnectAll,"connect all changes the same control to disconnect all");
        var all=Snapshot();
        check(all.Targets.SequenceEqual(rows) && all.Matches(rows),"one confirmation covers all attached letters");
        var confirm=new OverlayConfirmation();
        var question=confirm.Begin();
        confirm.Finish(false,true);
        check(!await question && all.Matches(rows),"cancel leaves every connection intact");
        rows[1].Session=new object();
        check(!all.Matches(rows),"same letter with a new session invalidates the pending disconnect");
        rows[1].Session=null;
        var partial=Snapshot();
        check(Next()==BatchAction.DisconnectAll && partial.Targets.SequenceEqual([rows[0],rows[2]]),
            "partially connected list keeps disconnect all and skips offline folders");
        check(Next(1)==BatchAction.ConnectPicked,"individual checked folders still connect in a mixed list");
        rows[1].Session=new object();
        check(!partial.Matches(rows),"new connection while dialog is open invalidates approval");
        var attempted=new List<string>();
        var gate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait=Snapshot().ReleaseAsync(async d=>
        {
            attempted.Add(d.Name);
            await gate.Task;
            if (d==rows[1]) return false;
            d.Session=null;
            return true;
        });
        check(attempted.SequenceEqual(["Z","Y","X"]) && !wait.IsCompleted,
            "independent idle checks run concurrently and each drive is requested once");
        gate.SetResult(true);
        var blocked=await wait;
        check(blocked.SequenceEqual([rows[1]]) && rows[1].Session!=null && Next()==BatchAction.DisconnectAll,
            "busy drive stays connected and button remains disconnect all");
        var retry=Snapshot();
        check(retry.Targets.SequenceEqual([rows[1]]),"a second release attempt targets only the remaining drive");
        var result=await retry.ReleaseAsync(d=> { d.Session=null; return Task.FromResult(true); });
        check(result.Length==0 && Next()==BatchAction.ConnectAll,"last release restores connect all");
        rows[0].Session=new object();
        var stale=Snapshot();
        rows[0].Session=new object();
        bool touched=false;
        var missed=await stale.ReleaseAsync(d=> { touched=true; return Task.FromResult(true); });
        check(!touched && missed.Length==1,"stale session is never sent to the release routine");
        var held=await Snapshot().ReleaseAsync(d=>Task.FromResult(true));
        check(held.Length==1,"a lingering lease is not counted as released");
    }
}
