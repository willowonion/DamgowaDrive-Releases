namespace Drive.Core;

public static class OverlaySelection
{
    // When a checked row becomes busy, an empty selection must not mean 'all'.
    public static T[] Targets<T>(IEnumerable<T> visible,bool checkedOnly,
        Func<T,bool> pick,Func<T,bool> available) where T : class =>
        visible.Where(x => (!checkedOnly || pick(x)) && available(x)).Distinct().ToArray();

    public static bool SameTargets<T>(IEnumerable<T> asked,IEnumerable<T> current) where T : class =>
        asked.SequenceEqual(current,ReferenceEqualityComparer.Instance);
}

// Only the current interaction may approve a disconnect or network switch.
public sealed class OverlayConfirmation
{
    private TaskCompletionSource<bool>? active;
    public bool Pending => active!=null;

    public Task<bool> Begin()
    {
        if (Pending) return Task.FromResult(false);
        active=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return active.Task;
    }

    public void Finish(bool accepted,bool visible)
    {
        var prior=active;
        active=null;
        prior?.TrySetResult(accepted && visible);
    }
}
