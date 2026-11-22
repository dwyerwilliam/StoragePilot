namespace StoragePilot.Core.Policy;

public sealed record PolicySettings
{
    public bool ReportOnly { get; init; }
    public bool DisableElevation { get; init; }
    public IReadOnlySet<string> DisabledRules { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlySet<string> ForceDefaultOffRules { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public string HelpdeskName { get; init; } = "your IT team";
    public string? HelpdeskUrl { get; init; }
    public string? HelpdeskPhone { get; init; }
    public int LowSpaceWarningPercent { get; init; } = 15;
    public int CriticalSpacePercent { get; init; } = 5;
    public int? StaleProfileDays { get; init; }
    public IReadOnlyList<string> ProtectedProfiles { get; init; } = [];
    public int? ConfigMgrCacheMinDays { get; init; }
    public IReadOnlyList<string> ExcludedPaths { get; init; } = [];
    public bool MachineAuditEnabled { get; init; } = true;
    public bool AllowCliClean { get; init; }
    public string? CustomRulesFile { get; init; }
    public bool IsManaged { get; init; }        // true if ANY value was present
}
