using System.Diagnostics;
using System.Runtime.InteropServices;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Deletes unused ConfigMgr client cache elements through the client API (TECHNICAL_SPEC 15.6.3). Folders inside
/// ccmcache are never deleted directly.</summary>
public sealed class ConfigMgrCacheExecutor : ICleanupExecutor
{
    private readonly IConfigMgrCacheClient _client;
    private readonly Serilog.ILogger _log;

    public ConfigMgrCacheExecutor(IConfigMgrCacheClient client, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(log);
        _client = client;
        _log = log;
    }

    public ActionType Type => ActionType.ConfigMgrCache;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.Run(() => Execute(rule, context, progress, stopToken), CancellationToken.None);

    private ActionResult Execute(RuleDefinition rule, CleanupExecutionContext context, IProgress<ActionProgress> progress,
        CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        if (!context.Environment.IsElevated)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs administrator.");
        }

        // Policy can only raise the catalog age, never lower it (19.2, FR-POL-04).
        int catalogDays = int.Parse(rule.Action.Parameters["minDaysSinceReference"], System.Globalization.CultureInfo.InvariantCulture);
        int minDays = Math.Max(catalogDays, context.Policy.ConfigMgrCacheMinDays ?? 0);
        DateTime cutoffUtc = context.NowUtc.AddDays(-minDays);

        var tally = new ExecutorSupport.Tally();
        var throttle = new ExecutorSupport.ProgressThrottle();
        foreach (ConfigMgrCacheElement element in _client.GetElements())
        {
            if (stopToken.IsCancellationRequested)
            {
                tally.Cancelled = true;
                break;
            }

            // Only content that nothing references and that was last used before the cutoff is eligible (15.6.3 step 3).
            if (element.ReferenceCount != 0 || element.LastReferenceTimeUtc > cutoffUtc)
            {
                continue;
            }

            if (context.DryRun)
            {
                continue;
            }

            try
            {
                _client.DeleteElement(element.CacheElementId);
                tally.CountDone(element.SizeBytes);
            }
            catch (COMException ex)
            {
                _log.Warning(ex, "The ConfigMgr cache element {ContentId} could not be deleted and is skipped.", element.ContentId);
                tally.AddSkip(element.Location, SkipReason.Other, ex.Message, countAsItem: true);
            }

            throttle.Report(progress, rule.Id, tally.ItemsDone, -1, tally.BytesFreed, element.Location, force: false);
        }

        return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
    }
}
