using System.Diagnostics;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Removes approved unused profiles through Win32_UserProfile (TECHNICAL_SPEC 15.6.9). Each profile is re-checked
/// against a fresh candidate list before it is removed.</summary>
public sealed class RemoveUserProfilesExecutor : ICleanupExecutor
{
    private readonly IProfileRemover _remover;
    private readonly Serilog.ILogger _log;

    public RemoveUserProfilesExecutor(IProfileRemover remover, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(remover);
        ArgumentNullException.ThrowIfNull(log);
        _remover = remover;
        _log = log;
    }

    public ActionType Type => ActionType.RemoveUserProfiles;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.Run(() => Execute(action, rule, context, progress, stopToken), CancellationToken.None);

    private ActionResult Execute(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        if (!context.Environment.IsElevated)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs administrator.");
        }

        if (action.ApprovedItems is not { Count: > 0 } approved)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NothingToDo, clock.Elapsed);
        }

        EnvironmentInfo env = context.Environment;
        int catalogDays = int.Parse(rule.Action.Parameters["minDaysUnused"], System.Globalization.CultureInfo.InvariantCulture);
        int minDays = Math.Max(catalogDays, context.Policy.StaleProfileDays ?? 0);

        var protectedSids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in context.Policy.ProtectedProfiles)
        {
            if (entry.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase))
            {
                protectedSids.Add(entry);
                continue;
            }

            foreach (UserProfileInfo profile in env.Profiles)
            {
                if (string.Equals(profile.AccountName, entry, StringComparison.OrdinalIgnoreCase))
                {
                    protectedSids.Add(profile.Sid);
                }
            }
        }

        string interactiveSid = env.InteractiveUser?.Sid ?? string.Empty;
        IReadOnlyList<RemovableProfile> candidates =
            _remover.GetCandidates(minDays, protectedSids, interactiveSid, env.ProcessUserSid);

        var tally = new ExecutorSupport.Tally();
        foreach (ApprovedItem item in approved)
        {
            if (stopToken.IsCancellationRequested)
            {
                tally.Cancelled = true;
                break;
            }

            RemovableProfile? candidate = item.ExternalId is null
                ? null
                : candidates.FirstOrDefault(c => string.Equals(c.Sid, item.ExternalId, StringComparison.OrdinalIgnoreCase));
            if (candidate is null || protectedSids.Contains(candidate.Sid))
            {
                // The profile was used, signed in or protected since the scan (15.6.9).
                tally.AddSkip(item.Path, SkipReason.ChangedSinceScan, "No longer eligible for removal.", countAsItem: true);
                continue;
            }

            if (context.DryRun)
            {
                tally.AddDoneItem(item, item.Bytes);
                continue;
            }

            try
            {
                _remover.Remove(candidate.Sid);
                tally.AddDoneItem(item, item.Bytes);
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "The profile {Path} could not be removed and is skipped.", item.Path);
                tally.AddSkip(item.Path, SkipReason.Other, ex.Message, countAsItem: true);
            }

            progress.Report(new ActionProgress(rule.Id, tally.ItemsDone, approved.Count, tally.BytesFreed, item.Path));
        }

        return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
    }
}
