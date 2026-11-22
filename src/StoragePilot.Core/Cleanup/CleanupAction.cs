using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>One approved action of a plan (TECHNICAL_SPEC 15.1). The runner re-checks it against the catalog.</summary>
public sealed record CleanupAction
{
    public required string RuleId { get; init; }
    public required ActionType ActionType { get; init; }    // re-checked against the catalog
    public required RuleScope Scope { get; init; }
    public required DeleteMode DeleteMode { get; init; }
    public IReadOnlyList<string> ProfileSids { get; init; } = [];
    public IReadOnlyList<ApprovedItem>? ApprovedItems { get; init; } // PerItem rules only
}

/// <summary>An item the user approved in the details panel, with the metadata the scan saw (TECHNICAL_SPEC 15.1).</summary>
public sealed record ApprovedItem(FindingItemKind Kind, string Path, long Bytes, long LogicalBytes,
                                  long LastWriteFileTime, string? ExternalId);
