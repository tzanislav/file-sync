namespace FileSync.Web.Services;

/// <summary>
/// Serializes inventory mutations in this Coordinator process.
/// The inventory table has a unique source-path key, so its read-then-insert
/// operations must not overlap a scan, watcher event, or browser acknowledgement.
/// </summary>
public sealed class InventoryWriteGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        return new Releaser(_gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public void Dispose()
        {
            Interlocked.Exchange(ref _gate, null)?.Release();
        }
    }
}
