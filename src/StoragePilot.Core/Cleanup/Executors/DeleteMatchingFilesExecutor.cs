using System.Diagnostics;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Deletes the files of bulk rules that match their filters (TECHNICAL_SPEC 15.6.1).</summary>
public sealed class DeleteMatchingFilesExecutor : ICleanupExecutor
{
    private readonly Serilog.ILogger _log;

    public DeleteMatchingFilesExecutor(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public ActionType Type => ActionType.DeleteMatchingFiles;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.Run(() => Execute(action, rule, context, progress, stopToken), CancellationToken.None);

    private ActionResult Execute(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        var tally = new ExecutorSupport.Tally();
        var throttle = new ExecutorSupport.ProgressThrottle();

        foreach (UserProfileInfo? profile in ExecutorSupport.ProfilesFor(action, rule, context.Environment, _log))
        {
            foreach (ExecutorSupport.ResolvedTarget resolved in ExecutorSupport.ResolveRoots(rule, profile, context, _log))
            {
                if (stopToken.IsCancellationRequested)
                {
                    tally.Cancelled = true;
                    return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
                }

                CleanTarget(resolved, context, tally, throttle, progress, rule.Id, stopToken);
                if (tally.Cancelled)
                {
                    return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
                }
            }
        }

        return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
    }

    private void CleanTarget(ExecutorSupport.ResolvedTarget resolved, CleanupExecutionContext context, ExecutorSupport.Tally tally,
        ExecutorSupport.ProgressThrottle throttle, IProgress<ActionProgress> progress, string ruleId, CancellationToken stopToken)
    {
        TargetDefinition target = resolved.Target;
        if (target.Mode == TargetMode.WholeFolder)
        {
            _log.Error("Target mode WholeFolder is not valid for a bulk rule ({RuleId}) and is skipped.", ruleId);
            tally.AddSkip(resolved.Root, SkipReason.Other, "Unsupported target mode", countAsItem: true);
            return;
        }

        IReadOnlyList<string> excludeFolders = ExecutorSupport.ResolveExcludeFolders(target, resolved.Profile, context, _log);
        FileFilter filter = ExecutorSupport.CreateFilter(target, excludeFolders, context);

        if (target.Mode == TargetMode.File)
        {
            // The root of a File target is the file itself (15.6.1).
            if (!ExecutorSupport.TryReadFile(resolved.Root, out WalkedFile file) || !ExecutorSupport.Matches(filter, file))
            {
                return;
            }

            DeleteOutcome outcome = context.Deleter.DeleteFile(file.FullPath, [resolved.Root], DeleteIntent.ExactFile);
            tally.RecordFile(file, outcome, countAsItem: true);
            return;
        }

        ExecutorSupport.CleanDirectory(resolved.Root, target.Recurse, file => ExecutorSupport.Matches(filter, file),
            removeEmptyFolders: target.Recurse, context, tally, throttle, progress, ruleId, stopToken);
    }
}
