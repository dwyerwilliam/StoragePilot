namespace StoragePilot.Core.Cleanup;

/// <summary>The user's approved set of actions (TECHNICAL_SPEC 15.1). It is serialized for the worker in Phase 8.</summary>
public sealed record CleanupPlan
{
    public required Guid PlanId { get; init; }
    public required DateTime CreatedUtc { get; init; }
    public required string CreatedBySid { get; init; }
    public required string TargetUserSid { get; init; }
    public required IReadOnlyList<CleanupAction> Actions { get; init; }
    public IReadOnlyList<string> UserExclusions { get; init; } = [];   // can only restrict deletion
}
