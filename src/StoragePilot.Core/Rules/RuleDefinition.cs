using StoragePilot.Core.Model;

namespace StoragePilot.Core.Rules;

/// <summary>The whole rules.json document (§12.2).</summary>
public sealed record RuleCatalogDocument(int SchemaVersion, IReadOnlyList<RuleDefinition> Rules);

/// <summary>Static rule data from rules.json. Never changes at runtime (§12.1).</summary>
public sealed record RuleDefinition
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required string Description { get; init; }
    public required string WhySafe { get; init; }
    public required string Consequence { get; init; }
    public required SafetyLevel Safety { get; init; }
    public required RuleScope Scope { get; init; }
    public ProfileMode ProfileMode { get; init; } = ProfileMode.TargetUser;
    public required Category Category { get; init; }
    public bool DefaultSelected { get; init; }
    public IReadOnlyList<string> RequiresSignals { get; init; } = [];
    public string? OwnedBy { get; init; }
    public IReadOnlyList<TargetDefinition> Targets { get; init; } = [];
    public required ActionDefinition Action { get; init; }
    public PreconditionDefinition Preconditions { get; init; } = new();
    public EstimateSource Estimate { get; init; } = EstimateSource.Scan;
    public bool LongRunning { get; init; }
    public string? SettingsUri { get; init; }
}

public sealed record TargetDefinition
{
    public required string Path { get; init; }
    public TargetMode Mode { get; init; } = TargetMode.Directory;
    public IReadOnlyList<string> Include { get; init; } = ["*"];
    public IReadOnlyList<string> Exclude { get; init; } = [];
    public IReadOnlyList<string> ExcludeFolders { get; init; } = []; // path templates (tokens allowed)
    public int MinAgeDays { get; init; }
    public bool Recurse { get; init; } = true;
    public long MinFileBytes { get; init; }
}

public sealed record ActionDefinition
{
    public required ActionType Type { get; init; }
    public DeleteMode DeleteMode { get; init; } = DeleteMode.Permanent;
    public ItemSelection ItemSelection { get; init; } = ItemSelection.Bulk;
    public Dictionary<string, string> Parameters { get; init; } = new();
}

public sealed record ProcessRequirement(string Name, string DisplayName);

public sealed record PreconditionDefinition
{
    public IReadOnlyList<ProcessRequirement> ProcessesNotRunning { get; init; } = [];
    public bool WindowsUpdateIdle { get; init; }
    public bool RequiresCleanmgr { get; init; }
    public bool RequiresInteractiveUserProcess { get; init; } // must run as the signed-in user (not over-the-shoulder)
}
