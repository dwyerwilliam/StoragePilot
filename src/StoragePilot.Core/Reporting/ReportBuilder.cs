using System.Reflection;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Treemap;

namespace StoragePilot.Core.Reporting;

/// <summary>Builds the report model from a scan, the environment, the findings and an optional cleanup (TECHNICAL_SPEC 21.1).
/// DI singleton (18.3). The CLI constructs it directly.</summary>
public sealed class ReportBuilder
{
    private const long TenGigabytes = 10L * 1024 * 1024 * 1024;
    private const long TwentyFiveGigabytes = 25L * 1024 * 1024 * 1024;
    private const int MaxTopFolders = 20;

    private static readonly string AppVersionText =
        typeof(ReportBuilder).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(ReportBuilder).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";

    private readonly PolicySettings _policy;

    public ReportBuilder(PolicySettings policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        _policy = policy;
    }

    public ReportModel Build(ScanResult scan, EnvironmentInfo env, IReadOnlyList<Finding> findings,
                             CleanupSessionResult? cleanup, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(findings);

        return new ReportModel
        {
            GeneratedUtc = nowUtc,
            AppVersion = AppVersionText,
            ComputerName = env.ComputerName,
            UserName = env.InteractiveUser?.DisplayName,
            OsVersion = $"Windows 11 {env.OsDisplayVersion} ({env.OsBuild}.{env.OsUbr})",
            Management = env.Management,
            Volume = new ReportVolume(scan.Volume.TotalBytes, scan.Volume.FreeBytes, scan.Volume.UsedBytes,
                                      scan.Volume.FreePercent, HealthOf(scan.Volume, _policy)),
            Scan = new ReportScan(scan.FilesScanned, scan.DirectoriesScanned, scan.Duration.TotalSeconds, scan.WasElevated,
                                  scan.UnaccountedBytes, scan.AccessDeniedCount),
            TopFolders = TopFolders(scan.Root),
            Categories = Categories(scan),
            Findings = findings
                .Where(finding => finding.Status != FindingStatus.DisabledByPolicy)
                .Select(ToReportFinding)
                .ToList(),
            Cleanup = cleanup is null ? null : new ReportCleanup(cleanup.StartedUtc, cleanup.MeasuredBytesFreed, cleanup.Results),
        };
    }

    /// <summary>"Healthy", "Low" or "Critical" with the 19.2 thresholds (the same rule as Home).</summary>
    public static string HealthOf(VolumeInfo volume, PolicySettings policy)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(policy);
        double freePercent = volume.FreePercent;
        if (volume.FreeBytes < TenGigabytes || freePercent < policy.CriticalSpacePercent)
        {
            return "Critical";
        }

        if (volume.FreeBytes < TwentyFiveGigabytes || freePercent < policy.LowSpaceWarningPercent)
        {
            return "Low";
        }

        return "Healthy";
    }

    /// <summary>Directories with depth 1 to 3, largest first, at most 20. Walks with an explicit stack (G-19).</summary>
    private static IReadOnlyList<ReportFolder> TopFolders(DirectoryNode root)
    {
        var folders = new List<ReportFolder>();
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode directory = stack.Pop();
            if (directory.Depth is >= 1 and <= 3)
            {
                folders.Add(new ReportFolder(directory.GetFullPath(), directory.TotalAllocated,
                                             ColorPalette.LegendLabel(directory.Category)));
            }

            if (directory.Depth >= 3)
            {
                continue;
            }

            foreach (DirectoryNode child in directory.Children)
            {
                if ((child.Flags & NodeFlags.Removed) == 0)
                {
                    stack.Push(child);
                }
            }
        }

        return folders.OrderByDescending(folder => folder.Bytes).Take(MaxTopFolders).ToList();
    }

    /// <summary>The attributed size of every file, grouped by its category, plus unknown space. Largest first.</summary>
    private static IReadOnlyList<ReportCategory> Categories(ScanResult scan)
    {
        var totals = new Dictionary<Category, long>();
        var stack = new Stack<DirectoryNode>();
        stack.Push(scan.Root);
        while (stack.Count > 0)
        {
            DirectoryNode directory = stack.Pop();
            foreach (FileRecord file in directory.Files)
            {
                totals.TryGetValue(file.Category, out long sum);
                totals[file.Category] = sum + file.AttributedAllocated;
            }

            foreach (DirectoryNode child in directory.Children)
            {
                stack.Push(child);
            }
        }

        var categories = totals
            .Select(pair => new ReportCategory(ColorPalette.LegendLabel(pair.Key), pair.Value))
            .ToList();
        categories.Add(new ReportCategory("Unknown space", scan.UnaccountedBytes));
        return categories.OrderByDescending(category => category.Bytes).ToList();
    }

    private static ReportFinding ToReportFinding(Finding finding) => new(
        finding.Rule.Id,
        finding.Rule.Title,
        finding.Rule.Safety.ToString(),
        finding.Status.ToString(),
        finding.EstimatedBytes,
        finding.Confidence.ToString(),
        finding.ItemCount);
}
