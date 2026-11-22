namespace StoragePilot.Core.Cleanup;

public sealed record CleanupSessionResult
{
    public required Guid SessionId { get; init; }
    public required DateTime StartedUtc { get; init; }
    public required DateTime FinishedUtc { get; init; }
    public required long FreeBytesBefore { get; init; }
    public required long FreeBytesAfter { get; init; }
    public required IReadOnlyList<ActionResult> Results { get; init; }
    public long MeasuredBytesFreed => Math.Max(0, FreeBytesAfter - FreeBytesBefore);
}
