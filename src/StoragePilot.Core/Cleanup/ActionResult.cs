namespace StoragePilot.Core.Cleanup;

/// <summary>How one action ended (TECHNICAL_SPEC 15.1).</summary>
public enum ActionOutcome { Succeeded, PartiallySucceeded, Failed, Blocked, NotRun, Cancelled, NothingToDo }

/// <summary>Why one item was skipped.</summary>
public enum SkipReason { InUse, AccessDenied, ChangedSinceScan, Protected, NotFound, PathTooLong, CancelledByUser, Other }

public sealed record SkippedItem(string Path, SkipReason Reason, string? Detail);

public sealed record ActionResult
{
    public required string RuleId { get; init; }
    public required ActionOutcome Outcome { get; init; }
    public long BytesFreed { get; init; }
    public long ItemsDone { get; init; }
    public long ItemsSkipped { get; init; }
    public Dictionary<SkipReason, long> SkipCounts { get; init; } = new();
    public IReadOnlyList<SkippedItem> SkippedSamples { get; init; } = [];   // first 100
    public IReadOnlyList<ApprovedItem> DoneItems { get; init; } = [];      // PerItem executors only: the items that were removed (for audit Item records)
    public string? Message { get; init; }                                    // user-facing
    public TimeSpan Duration { get; init; }
}
