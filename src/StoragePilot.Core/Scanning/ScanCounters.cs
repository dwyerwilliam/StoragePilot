using System.Collections.Concurrent;
using System.Threading;

namespace StoragePilot.Core.Scanning;

/// <summary>Shared mutable counters. Fields (not properties) so Interlocked can use them.</summary>
internal sealed class ScanCounters
{
    public long Files;
    public long Directories;
    public long AllocatedBytes;
    public long AccessDenied;
    public long Errors;
    public int Pending;                 // directories queued or in progress
    public volatile string CurrentPath = string.Empty;
    public readonly ConcurrentQueue<string> AccessDeniedPaths = new();
    private int _deniedRecorded;

    public void RecordDenied(string path)
    {
        if (Interlocked.Increment(ref _deniedRecorded) <= 500)
        {
            AccessDeniedPaths.Enqueue(path);
        }
    }
}
