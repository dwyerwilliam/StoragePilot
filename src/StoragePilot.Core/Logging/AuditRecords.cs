using StoragePilot.Core.Cleanup;

namespace StoragePilot.Core.Logging;

/// <summary>One audit line: an action, an item, or a manual recycle (TECHNICAL_SPEC 20.3).</summary>
public sealed record AuditRecord
{
    public required DateTime TimestampUtc { get; init; }
    public required Guid SessionId { get; init; }
    public required string RecordType { get; init; }     // "Action" | "Item" | "ManualRecycle"
    public required string ProcessUser { get; init; }
    public string? TargetUser { get; init; }
    public bool Elevated { get; init; }
    public string? RuleId { get; init; }
    public string? ActionType { get; init; }
    public string? Path { get; init; }
    public long Bytes { get; init; }
    public string? Outcome { get; init; }
    public string? Reason { get; init; }
}

/// <summary>One line per cleanup session in sessions.jsonl (TECHNICAL_SPEC 20.3).</summary>
public sealed record SessionSummaryRecord
{
    public required Guid SessionId { get; init; }
    public required string ComputerName { get; init; }
    public required DateTime StartedUtc { get; init; }
    public required DateTime FinishedUtc { get; init; }
    public required string ProcessUser { get; init; }
    public string? TargetUser { get; init; }
    public bool Elevated { get; init; }
    public bool WorkerUsed { get; init; }
    public long FreeBytesBefore { get; init; }
    public long FreeBytesAfter { get; init; }
    public required IReadOnlyList<ActionResult> Results { get; init; }
}
