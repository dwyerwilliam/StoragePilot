namespace StoragePilot.Core.Scanning;

/// <summary>Snapshot sent to the UI at most 10 times per second.</summary>
public sealed record ScanProgress(
    long Files, long Directories, long AllocatedBytes, long AccessDenied,
    string CurrentPath, TimeSpan Elapsed, long VolumeUsedBytes)
{
    /// <summary>0..0.99. Allocated-so-far divided by used space (FR-SCN in SCR-02).</summary>
    public double Fraction => VolumeUsedBytes <= 0 ? 0 : Math.Min(0.99, (double)AllocatedBytes / VolumeUsedBytes);
}
