using System.Globalization;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;

namespace StoragePilot.Core.Reporting;

/// <summary>Plain-text summary for a helpdesk ticket. At most 25 lines (TECHNICAL_SPEC 21.2).</summary>
public static class TicketSummaryWriter
{
    private const int MaxTopFolders = 5;
    private const int MaxNeedsItLines = 8;

    private sealed record NeedsItEntry(string Title, long? Bytes, string Reason);

    public static string ToText(ReportModel model, PolicySettings policy)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(policy);

        var lines = new List<string>
        {
            $"Storage Pilot report: {model.ComputerName}, {LocalTime(model.GeneratedUtc)}",
            $"User: {model.UserName ?? "unknown"} | {model.OsVersion}",
            $"C: {SizeFormatter.Format(model.Volume.FreeBytes)} free of {SizeFormatter.Format(model.Volume.TotalBytes)} " +
                $"({model.Volume.FreePercent.ToString("0", CultureInfo.InvariantCulture)}% free): {model.Volume.Health}",
            $"Managed by: {ManagedBy(model.Management)}",
            "Largest folders:",
        };

        int rank = 0;
        foreach (ReportFolder folder in model.TopFolders.Take(MaxTopFolders))
        {
            rank++;
            lines.Add($"  {rank}. {folder.Path} ({SizeFormatter.Format(folder.Bytes)})");
        }

        if (model.Cleanup is not null)
        {
            lines.Add($"Cleaned this session: {SizeFormatter.Format(model.Cleanup.MeasuredBytesFreed)}");
        }

        List<NeedsItEntry> needsIt = NeedsIt(model);
        if (needsIt.Count > 0)
        {
            lines.Add("Needs IT:");
            foreach (NeedsItEntry entry in needsIt.Take(MaxNeedsItLines))
            {
                string size = entry.Bytes is { } bytes ? SizeFormatter.Format(bytes) : "size unknown";
                lines.Add($"  - {entry.Title} ({size}): {entry.Reason}");
            }
        }

        string contact = policy.HelpdeskPhone is null
            ? policy.HelpdeskName
            : $"{policy.HelpdeskName} {policy.HelpdeskPhone}";
        lines.Add($"Contact: {contact}");

        return string.Join("\r\n", lines);
    }

    /// <summary>Findings that need an administrator, plus cleanup results that were refused for administrator approval or by
    /// the organization. Largest first.</summary>
    private static List<NeedsItEntry> NeedsIt(ReportModel model)
    {
        var entries = new List<NeedsItEntry>();
        var needsAdminIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ReportFinding finding in model.Findings.Where(finding => finding.Status == "NeedsAdmin"))
        {
            needsAdminIds.Add(finding.Id);
            entries.Add(new NeedsItEntry(finding.Title, finding.EstimatedBytes > 0 ? finding.EstimatedBytes : null,
                                         "needs an administrator"));
        }

        if (model.Cleanup is not null)
        {
            foreach (ActionResult result in model.Cleanup.Results)
            {
                if (result.Outcome != ActionOutcome.NotRun || !IsAdminRefusal(result.Message)
                    || needsAdminIds.Contains(result.RuleId))
                {
                    continue;
                }

                entries.Add(new NeedsItEntry(result.RuleId, null, result.Message ?? "needs an administrator"));
            }
        }

        return entries.OrderByDescending(entry => entry.Bytes ?? 0).ToList();
    }

    private static bool IsAdminRefusal(string? message) =>
        message is not null
        && (message.Contains("administrator", StringComparison.OrdinalIgnoreCase)
            || message.Contains("organization", StringComparison.OrdinalIgnoreCase));

    /// <summary>The names of the management signals that are true, or "none".</summary>
    private static string ManagedBy(ManagementSignals signals)
    {
        var names = new List<string>();
        if (signals.DomainJoined) names.Add(nameof(ManagementSignals.DomainJoined));
        if (signals.EntraJoined) names.Add(nameof(ManagementSignals.EntraJoined));
        if (signals.IntuneEnrolled) names.Add(nameof(ManagementSignals.IntuneEnrolled));
        if (signals.IntuneManagementExtension) names.Add(nameof(ManagementSignals.IntuneManagementExtension));
        if (signals.ConfigMgrClient) names.Add(nameof(ManagementSignals.ConfigMgrClient));
        if (signals.PatchMyPc) names.Add(nameof(ManagementSignals.PatchMyPc));
        if (signals.WsusConfigured) names.Add(nameof(ManagementSignals.WsusConfigured));
        if (signals.FsLogixProfiles) names.Add(nameof(ManagementSignals.FsLogixProfiles));
        if (signals.CitrixVda) names.Add(nameof(ManagementSignals.CitrixVda));
        if (signals.AzureVirtualDesktop) names.Add(nameof(ManagementSignals.AzureVirtualDesktop));
        if (signals.Tanium) names.Add(nameof(ManagementSignals.Tanium));
        if (signals.BigFix) names.Add(nameof(ManagementSignals.BigFix));
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    private static string LocalTime(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
