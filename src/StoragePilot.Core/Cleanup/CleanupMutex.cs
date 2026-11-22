namespace StoragePilot.Core.Cleanup;

/// <summary>Allows one cleanup session at a time (TECHNICAL_SPEC 15.2, FR-CLN-09). It is a named Semaphore, not a Mutex: a
/// Mutex must be released on the thread that acquired it, and RunAsync resumes on other threads after each await.</summary>
public sealed class CleanupMutex : IDisposable
{
    public const string DefaultName = @"Global\StoragePilot.Cleanup";

    private readonly Semaphore _semaphore;
    private bool _held;

    public CleanupMutex(string name = DefaultName)
    {
        _semaphore = new Semaphore(initialCount: 1, maximumCount: 1, name);   // opens the existing one if another process created it
    }

    /// <summary>Zero timeout: true if this session may run.</summary>
    public bool TryAcquire()
    {
        _held = _semaphore.WaitOne(0);
        return _held;
    }

    public void Dispose()
    {
        if (_held)
        {
            _semaphore.Release();
            _held = false;
        }

        _semaphore.Dispose();
    }
}
