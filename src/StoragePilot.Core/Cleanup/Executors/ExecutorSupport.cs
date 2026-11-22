using System.Diagnostics;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Shared logic for the executors: live roots (15.5), filters, directory cleanup (15.6.1), progress throttling
/// and result tallies. Internal: the public contract is ICleanupExecutor.</summary>
internal static class ExecutorSupport
{
    /// <summary>One live root of one rule target, for one profile (null for machine rules).</summary>
    public sealed record ResolvedTarget(string Root, TargetDefinition Target, UserProfileInfo? Profile);

    /// <summary>Profiles named by the action, mapped to the environment by SID. Unknown SIDs are skipped and logged.
    /// Machine rules run once with no profile.</summary>
    public static IReadOnlyList<UserProfileInfo?> ProfilesFor(CleanupAction action, RuleDefinition rule, EnvironmentInfo env, Serilog.ILogger log)
    {
        if (rule.Scope == RuleScope.Machine)
        {
            return [null];
        }

        var profiles = new List<UserProfileInfo?>();
        foreach (string sid in action.ProfileSids)
        {
            UserProfileInfo? profile = env.Profiles.FirstOrDefault(p => string.Equals(p.Sid, sid, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                log.Warning("Profile {Sid} of {RuleId} is not in the environment and is skipped.", sid, rule.Id);
                continue;
            }

            profiles.Add(profile);
        }

        return profiles;
    }

    /// <summary>Live roots of the rule's targets for one profile (15.5 steps 2 and 3). A root that fails the deny list is
    /// skipped and logged as an error, because it means the catalog points somewhere protected.</summary>
    public static List<ResolvedTarget> ResolveRoots(RuleDefinition rule, UserProfileInfo? profile, CleanupExecutionContext context,
                                                    Serilog.ILogger log)
    {
        var result = new List<ResolvedTarget>();
        if (rule.Scope == RuleScope.User && profile is null)
        {
            return result;
        }

        foreach (TargetDefinition target in rule.Targets)
        {
            IReadOnlyList<string> resolved;
            try
            {
                resolved = context.Tokens.Resolve(target.Path, profile);
            }
            catch (RuleCatalogException ex)
            {
                log.Error(ex, "Target {Target} of {RuleId} cannot be resolved and is skipped.", target.Path, rule.Id);
                continue;
            }

            foreach (string templatePath in resolved)
            {
                foreach (string live in context.Targets.ExpandLive(templatePath))
                {
                    string root = PathUtil.Normalize(live);
                    if (!context.Guard.IsRootAllowed(root))
                    {
                        log.Error("Root {Root} of {RuleId} is a protected location. This is a catalog bug and it is skipped.", root, rule.Id);
                        continue;
                    }

                    if (result.Any(existing => PathUtil.PathEquals(existing.Root, root) && ReferenceEquals(existing.Target, target)))
                    {
                        continue;
                    }

                    result.Add(new ResolvedTarget(root, target, profile));
                }
            }
        }

        return result;
    }

    /// <summary>ExcludeFolders of a target, resolved for the profile and normalized. Templates that fail are skipped.</summary>
    public static IReadOnlyList<string> ResolveExcludeFolders(TargetDefinition target, UserProfileInfo? profile, CleanupExecutionContext context,
                                                              Serilog.ILogger log)
    {
        var folders = new List<string>();
        foreach (string template in target.ExcludeFolders)
        {
            try
            {
                foreach (string path in context.Tokens.Resolve(template, profile))
                {
                    folders.Add(PathUtil.Normalize(path));
                }
            }
            catch (RuleCatalogException ex)
            {
                log.Error(ex, "Excluded folder {Template} cannot be resolved and is ignored.", template);
            }
        }

        return folders;
    }

    /// <summary>Filter for one target: name, age, size and attribute rules (12.5).</summary>
    public static FileFilter CreateFilter(TargetDefinition target, IReadOnlyList<string> excludeFolders, CleanupExecutionContext context) =>
        new(target, excludeFolders, context.UserExclusions, context.NowUtc);

    /// <summary>True when the walked file matches the filter. Uses the same metadata the scan used.</summary>
    public static bool Matches(FileFilter filter, WalkedFile file) =>
        filter.Matches(file.FullPath, file.Name, file.Allocated, file.CreationFileTime, file.LastWriteFileTime, file.Attributes);

    /// <summary>Reads the metadata of one file the way the scan did (same enumeration, same attributes and sizes).</summary>
    public static bool TryReadFile(string fullPath, out WalkedFile file)
    {
        string? parent = Path.GetDirectoryName(fullPath);
        string normalized = PathUtil.Normalize(fullPath);
        if (parent is not null)
        {
            foreach (WalkedFile candidate in SafeTreeWalker.EnumerateFiles(parent, recurse: false, allowCloudFolders: false, CancellationToken.None))
            {
                if (PathUtil.PathEquals(candidate.FullPath, normalized))
                {
                    file = candidate;
                    return true;
                }
            }
        }

        file = default;
        return false;
    }

    /// <summary>Section 15.6.1, Directory mode, for one root. Deletes the files that match (every file when matches is null),
    /// then removes empty folders deepest first when removeEmptyFolders is true. The root itself is never deleted.</summary>
    public static void CleanDirectory(string root, bool recurse, Func<WalkedFile, bool>? matches, bool removeEmptyFolders,
                                      CleanupExecutionContext context, Tally tally, ProgressThrottle throttle,
                                      IProgress<ActionProgress> progress, string ruleId, CancellationToken stopToken)
    {
        foreach (WalkedFile file in SafeTreeWalker.EnumerateFiles(root, recurse, allowCloudFolders: false, stopToken))
        {
            if (stopToken.IsCancellationRequested)
            {
                tally.Cancelled = true;
                return;
            }

            if (matches is not null && !matches(file))
            {
                continue;
            }

            DeleteOutcome outcome = context.Deleter.DeleteFile(file.FullPath, [root], DeleteIntent.FileUnderRoot);
            tally.RecordFile(file, outcome, countAsItem: true);
            throttle.Report(progress, ruleId, tally.ItemsDone, -1, tally.BytesFreed, file.FullPath, force: false);
        }

        if (!removeEmptyFolders)
        {
            return;
        }

        foreach (string directory in SafeTreeWalker.EnumerateDirectoriesDeepestFirst(root, stopToken))
        {
            if (stopToken.IsCancellationRequested)
            {
                tally.Cancelled = true;
                return;
            }

            DeleteOutcome outcome = context.Deleter.DeleteEmptyDirectory(directory, [root], DeleteIntent.EmptyDirectoryUnderRoot);

            // A folder that is not empty is left alone and is not a skip (15.3).
            if (!outcome.Deleted && outcome.Reason is { } reason)
            {
                tally.AddSkip(directory, reason, outcome.Detail, countAsItem: false);
            }
        }
    }

    /// <summary>Maps the tally to the outcome rules of 15.1.</summary>
    public static ActionOutcome OutcomeOf(Tally tally)
    {
        if (tally.Cancelled)
        {
            return ActionOutcome.Cancelled;
        }

        if (tally.ItemsDone == 0 && tally.ItemsSkipped == 0)
        {
            return ActionOutcome.NothingToDo;
        }

        if (tally.ItemsSkipped == 0)
        {
            return ActionOutcome.Succeeded;
        }

        return tally.ItemsDone == 0 ? ActionOutcome.Failed : ActionOutcome.PartiallySucceeded;
    }

    /// <summary>Builds the ActionResult for a finished tally.</summary>
    public static ActionResult ToResult(string ruleId, Tally tally, TimeSpan duration, string? message = null) =>
        new()
        {
            RuleId = ruleId,
            Outcome = OutcomeOf(tally),
            BytesFreed = tally.BytesFreed,
            ItemsDone = tally.ItemsDone,
            ItemsSkipped = tally.ItemsSkipped,
            SkipCounts = new Dictionary<SkipReason, long>(tally.SkipCounts),
            SkippedSamples = tally.SkippedSamples.ToList(),
            DoneItems = tally.DoneItems.ToList(),
            Message = message,
            Duration = duration,
        };

    /// <summary>An ActionResult with no counts, for actions that did not run or had nothing to do.</summary>
    public static ActionResult Simple(string ruleId, ActionOutcome outcome, TimeSpan duration, string? message = null) =>
        new()
        {
            RuleId = ruleId,
            Outcome = outcome,
            Message = message,
            Duration = duration,
        };

    /// <summary>Counts for one action. Samples of skipped items are kept up to 100 (15.1).</summary>
    public sealed class Tally
    {
        private const int MaxSamples = 100;

        public long ItemsDone { get; private set; }
        public long ItemsSkipped { get; private set; }
        public long BytesFreed { get; private set; }
        public bool Cancelled { get; set; }
        public Dictionary<SkipReason, long> SkipCounts { get; } = new();
        public List<SkippedItem> SkippedSamples { get; } = [];
        public List<ApprovedItem> DoneItems { get; } = [];

        /// <summary>Records a file outcome. countAsItem is false for files inside a folder item, where the folder is the item.</summary>
        public void RecordFile(WalkedFile file, DeleteOutcome outcome, bool countAsItem)
        {
            if (outcome.Deleted)
            {
                BytesFreed += file.Allocated;
                if (countAsItem)
                {
                    ItemsDone++;
                }

                return;
            }

            if (outcome.Reason is { } reason)
            {
                AddSkip(file.FullPath, reason, outcome.Detail, countAsItem);
            }
        }

        /// <summary>Counts one successful file (used by actions that do not delete, such as OneDrive).</summary>
        public void CountDone(long bytes)
        {
            ItemsDone++;
            BytesFreed += bytes;
        }

        /// <summary>Records a skipped path. Adds the reason and a sample; counts the item when countAsItem is true.</summary>
        public void AddSkip(string path, SkipReason reason, string? detail, bool countAsItem)
        {
            if (countAsItem)
            {
                ItemsSkipped++;
            }

            SkipCounts[reason] = SkipCounts.GetValueOrDefault(reason) + 1;
            if (SkippedSamples.Count < MaxSamples)
            {
                SkippedSamples.Add(new SkippedItem(path, reason, detail));
            }
        }

        /// <summary>Counts an approved item as skipped when its reasons were already recorded per file.</summary>
        public void CountItemSkipped() => ItemsSkipped++;

        /// <summary>Records a removed approved item (PerItem rules). Bytes are added here, not by the caller.</summary>
        public void AddDoneItem(ApprovedItem item, long bytes)
        {
            ItemsDone++;
            BytesFreed += bytes;
            DoneItems.Add(item);
        }

        /// <summary>Folds a per-folder tally into this one: bytes, skip reasons, samples and cancellation. Item counts are not merged.</summary>
        public void MergeFolder(Tally folder)
        {
            BytesFreed += folder.BytesFreed;
            Cancelled |= folder.Cancelled;
            foreach ((SkipReason reason, long count) in folder.SkipCounts)
            {
                SkipCounts[reason] = SkipCounts.GetValueOrDefault(reason) + count;
            }

            foreach (SkippedItem sample in folder.SkippedSamples)
            {
                if (SkippedSamples.Count >= MaxSamples)
                {
                    break;
                }

                SkippedSamples.Add(sample);
            }
        }
    }

    /// <summary>Reports progress at most every 200 items or every 250 ms, whichever comes first (15.5).</summary>
    public sealed class ProgressThrottle
    {
        private const long MaxItemsBetweenReports = 200;
        private const long MaxMillisBetweenReports = 250;

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastCount;
        private long _lastMillis = long.MinValue / 2;

        public void Report(IProgress<ActionProgress> progress, string ruleId, long done, long total, long bytes, string? currentItem, bool force)
        {
            long now = _clock.ElapsedMilliseconds;
            if (!force && done - _lastCount < MaxItemsBetweenReports && now - _lastMillis < MaxMillisBetweenReports)
            {
                return;
            }

            _lastCount = done;
            _lastMillis = now;
            progress.Report(new ActionProgress(ruleId, done, total, bytes, currentItem));
        }
    }
}
