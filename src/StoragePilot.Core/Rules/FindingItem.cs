namespace StoragePilot.Core.Rules;

/// <summary>One row in a finding's details list (§12.7).</summary>
public sealed record FindingItem
{
    public required FindingItemKind Kind { get; init; }
    public required string Path { get; init; }          // file/folder path; cache element folder; profile folder
    public required string DisplayName { get; init; }
    public required long Bytes { get; init; }           // size on disk
    public long LogicalBytes { get; init; }             // for change detection (files)
    public long FileCount { get; init; }
    public long LastWriteFileTime { get; init; }        // for change detection (files)
    public string? ExternalId { get; init; }            // ConfigMgr CacheElementId or profile SID
    public string? ProfileSid { get; init; }
    public string? Note { get; init; }                  // e.g. "Main file: GoogleChromeStandaloneEnterprise64.msi"
    public bool DefaultSelected { get; init; }          // PerItem rules: always false in v1
}
