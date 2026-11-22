using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Rules;

/// <summary>A rule evaluated against one scan and environment (§12.7).</summary>
public sealed record Finding
{
    public required RuleDefinition Rule { get; init; }
    public required FindingStatus Status { get; init; }
    public string? BlockReason { get; init; }
    public required long EstimatedBytes { get; init; }
    public required SizeConfidence Confidence { get; init; }
    public required long ItemCount { get; init; }
    public required IReadOnlyList<FindingItem> Items { get; init; }
    public required IReadOnlyList<UserProfileInfo> Profiles { get; init; }
    public required bool DefaultSelected { get; init; }
}
