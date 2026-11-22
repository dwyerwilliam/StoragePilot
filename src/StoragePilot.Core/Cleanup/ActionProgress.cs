namespace StoragePilot.Core.Cleanup;

/// <summary>Progress of one action. ItemsTotal = -1 means unknown (indeterminate progress).</summary>
public sealed record ActionProgress(string RuleId, long ItemsDone, long ItemsTotal, long BytesFreed, string? CurrentItem);
