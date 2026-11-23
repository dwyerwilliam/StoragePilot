using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Reporting;

/// <summary>The report written by the Export report button and the CLI (TECHNICAL_SPEC 21.1).</summary>
public sealed record ReportModel
{
    public int SchemaVersion { get; init; } = 1;
    public required DateTime GeneratedUtc { get; init; }
    public required string AppVersion { get; init; }
    public required string ComputerName { get; init; }
    public string? UserName { get; init; }                         // interactive user
    public required string OsVersion { get; init; }                // "Windows 11 24H2 (26100.2605)"
    public required ManagementSignals Management { get; init; }
    public required ReportVolume Volume { get; init; }
    public required ReportScan Scan { get; init; }
    public required IReadOnlyList<ReportFolder> TopFolders { get; init; }
    public required IReadOnlyList<ReportCategory> Categories { get; init; }
    public required IReadOnlyList<ReportFinding> Findings { get; init; }
    public ReportCleanup? Cleanup { get; init; }
}

public sealed record ReportVolume(long TotalBytes, long FreeBytes, long UsedBytes, double FreePercent, string Health);
public sealed record ReportScan(long Files, long Directories, double DurationSeconds, bool Elevated, long UnaccountedBytes, long AccessDeniedCount);
public sealed record ReportFolder(string Path, long Bytes, string Category);
public sealed record ReportCategory(string Category, long Bytes);
public sealed record ReportFinding(string Id, string Title, string Safety, string Status, long EstimatedBytes, string Confidence, long ItemCount);
public sealed record ReportCleanup(DateTime StartedUtc, long MeasuredBytesFreed, IReadOnlyList<ActionResult> Results);
