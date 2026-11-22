namespace StoragePilot.Core.Platform;

/// <summary>Management tooling detected on the device.</summary>
public sealed record ManagementSignals
{
    public bool DomainJoined { get; init; }
    public string? DomainName { get; init; }
    public bool EntraJoined { get; init; }
    public string? EntraTenantName { get; init; }
    public bool IntuneEnrolled { get; init; }
    public bool IntuneManagementExtension { get; init; }
    public bool ConfigMgrClient { get; init; }
    public string? ConfigMgrCachePath { get; init; }
    public bool PatchMyPc { get; init; }
    public IReadOnlyList<string> PatchMyPcEvidence { get; init; } = Array.Empty<string>();
    public bool WsusConfigured { get; init; }
    public bool FsLogixProfiles { get; init; }
    public bool CitrixVda { get; init; }
    public bool AzureVirtualDesktop { get; init; }
    public bool Tanium { get; init; }
    public bool BigFix { get; init; }

    public bool IsManaged => DomainJoined || EntraJoined || IntuneEnrolled || ConfigMgrClient;
}
