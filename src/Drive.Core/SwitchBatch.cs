namespace Drive.Core;

// A batch represents one explicit confirmation. The independent idle windows run at the
// same time. Only one letter is detached and remapped at a time on a given NAS.
public sealed class SwitchBatch : IDisposable
{
    private readonly SemaphoreSlim turn = new(1,1);
    private bool stopped;
    public async Task EnterAsync()
    {
        await turn.WaitAsync();
        if (stopped)
        {
            turn.Release();
            throw new DriveException("BatchSkipped");
        }
    }
    public void Leave(bool stop)
    {
        stopped |= stop;
        turn.Release();
    }
    public void Dispose() => turn.Dispose();
}
