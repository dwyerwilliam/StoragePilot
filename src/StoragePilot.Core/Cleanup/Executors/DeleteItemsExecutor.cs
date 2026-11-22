using System.Diagnostics;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Deletes the items the user approved in the details panel (TECHNICAL_SPEC 15.6.2). The logic is shared with
/// RecycleItemsExecutor, which differs only in how a file leaves the disk.</summary>
public sealed class DeleteItemsExecutor : ICleanupExecutor
{
    private readonly Serilog.ILogger _log;

    public DeleteItemsExecutor(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public ActionType Type => ActionType.DeleteItems;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.Run(() => ExecuteApprovedItems(action, rule, context, progress, stopToken, recycle: false, _log), CancellationToken.None);

    /// <summary>Runs the approved items. recycle true moves files to the Recycle Bin instead of deleting them.</summary>
    internal static ActionResult ExecuteApprovedItems(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken, bool recycle, Serilog.ILogger log)
    {
        var clock = Stopwatch.StartNew();
        IReadOnlyList<ApprovedItem>? items = action.ApprovedItems;
        if (items is null || items.Count == 0)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NothingToDo, clock.Elapsed);
        }

        if (recycle && context.RecycleBin is null)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Not available in this process.");
        }

        // Per-item rules work for the target user's profile (15.6.2 step 1), never for the elevated admin.
        UserProfileInfo? profile = rule.Scope == RuleScope.User ? context.Environment.TargetUserProfile : null;
        List<ExecutorSupport.ResolvedTarget> roots = ExecutorSupport.ResolveRoots(rule, profile, context, log);
        var rootPaths = roots.Select(root => root.Root).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var tally = new ExecutorSupport.Tally();
        var throttle = new ExecutorSupport.ProgressThrottle();
        long total = items.Count;
        foreach (ApprovedItem item in items)
        {
            if (stopToken.IsCancellationRequested)
            {
                tally.Cancelled = true;
                break;
            }

            throttle.Report(progress, rule.Id, tally.ItemsDone + tally.ItemsSkipped, total, tally.BytesFreed, item.Path, force: false);
            ProcessItem(item, rootPaths, roots, context, recycle, tally, throttle, progress, rule.Id, stopToken, log);
        }

        throttle.Report(progress, rule.Id, tally.ItemsDone + tally.ItemsSkipped, total, tally.BytesFreed, null, force: true);
        return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
    }

    private static void ProcessItem(ApprovedItem item, IReadOnlyList<string> rootPaths, List<ExecutorSupport.ResolvedTarget> roots,
        CleanupExecutionContext context, bool recycle, ExecutorSupport.Tally tally, ExecutorSupport.ProgressThrottle throttle,
        IProgress<ActionProgress> progress, string ruleId, CancellationToken stopToken, Serilog.ILogger log)
    {
        if (!TryNormalize(item.Path, out string path))
        {
            tally.AddSkip(item.Path, SkipReason.Protected, "Not a full path", countAsItem: true);
            return;
        }

        // The item must be one of the rule's live roots or inside one (15.6.2 step 1: IsSameOrUnder). A FolderContents or
        // WholeFolder item is often the root itself (for example user.dev-caches: the npm-cache folder). Files inside it are
        // still deleted with that folder as their root, so the folder itself survives FolderContents.
        if (!rootPaths.Any(root => PathUtil.IsSameOrUnder(path, root)))
        {
            tally.AddSkip(item.Path, SkipReason.Protected, "Outside the cleanup location", countAsItem: true);
            return;
        }

        switch (item.Kind)
        {
            case FindingItemKind.File:
                DeleteFileItem(item, path, rootPaths, context, recycle, tally);
                break;

            case FindingItemKind.FolderContents when recycle:
            case FindingItemKind.WholeFolder when recycle:
                tally.AddSkip(item.Path, SkipReason.Other, "Folders are not moved to the Recycle Bin.", countAsItem: true);
                break;

            case FindingItemKind.FolderContents:
                CleanFolderContents(item, path, roots, context, tally, throttle, progress, ruleId, stopToken, log);
                break;

            case FindingItemKind.WholeFolder:
                CleanWholeFolder(item, path, context, tally, throttle, progress, ruleId, stopToken);
                break;

            default:
                tally.AddSkip(item.Path, SkipReason.Other, $"Item kind {item.Kind} is not handled by this action.", countAsItem: true);
                break;
        }
    }

    /// <summary>A file is removed only if its size and last write time still match the scan (ChangedSinceScan otherwise).
    /// FileInfo reads metadata only; the file is not opened.</summary>
    private static void DeleteFileItem(ApprovedItem item, string path, IReadOnlyList<string> rootPaths,
        CleanupExecutionContext context, bool recycle, ExecutorSupport.Tally tally)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            tally.AddSkip(item.Path, SkipReason.NotFound, null, countAsItem: true);
            return;
        }

        if (info.Length != item.LogicalBytes || info.LastWriteTimeUtc.ToFileTimeUtc() != item.LastWriteFileTime)
        {
            tally.AddSkip(item.Path, SkipReason.ChangedSinceScan, "Changed since the scan. Scan again.", countAsItem: true);
            return;
        }

        DeleteOutcome outcome;
        if (recycle)
        {
            SafetyVerdict verdict = context.Guard.CheckDelete(path, rootPaths, DeleteIntent.FileUnderRoot);
            outcome = context.RecycleBin is { } bin
                ? bin.MoveToRecycleBin(path, verdict, context.OwnerWindow)
                : new DeleteOutcome(false, SkipReason.Other, "The Recycle Bin is not available.");
        }
        else
        {
            outcome = context.Deleter.DeleteFile(path, rootPaths, DeleteIntent.FileUnderRoot);
        }

        if (outcome.Deleted)
        {
            tally.AddDoneItem(item, item.Bytes);
        }
        else
        {
            tally.AddSkip(item.Path, outcome.Reason ?? SkipReason.Other, outcome.Detail, countAsItem: true);
        }
    }

    /// <summary>The rule's Directory logic on one folder, using the filter of the target that contains it.</summary>
    private static void CleanFolderContents(ApprovedItem item, string path, List<ExecutorSupport.ResolvedTarget> roots,
        CleanupExecutionContext context, ExecutorSupport.Tally tally, ExecutorSupport.ProgressThrottle throttle,
        IProgress<ActionProgress> progress, string ruleId, CancellationToken stopToken, Serilog.ILogger log)
    {
        if (!Directory.Exists(path))
        {
            tally.AddSkip(item.Path, SkipReason.NotFound, null, countAsItem: true);
            return;
        }

        ExecutorSupport.ResolvedTarget? container = roots
            .Where(root => PathUtil.IsSameOrUnder(path, root.Root))
            .OrderByDescending(root => root.Root.Length)
            .FirstOrDefault();
        if (container is null)
        {
            tally.AddSkip(item.Path, SkipReason.Protected, "Outside the cleanup location", countAsItem: true);
            return;
        }

        IReadOnlyList<string> excludeFolders = ExecutorSupport.ResolveExcludeFolders(container.Target, container.Profile, context, log);
        FileFilter filter = ExecutorSupport.CreateFilter(container.Target, excludeFolders, context);

        var folderTally = new ExecutorSupport.Tally();
        ExecutorSupport.CleanDirectory(path, container.Target.Recurse, file => ExecutorSupport.Matches(filter, file),
            removeEmptyFolders: container.Target.Recurse, context, folderTally, throttle, progress, ruleId, stopToken);

        tally.MergeFolder(folderTally);
        if (folderTally.Cancelled)
        {
            return;
        }

        if (folderTally.ItemsSkipped > 0)
        {
            tally.CountItemSkipped();
        }
        else if (folderTally.ItemsDone > 0)
        {
            tally.AddDoneItem(item, 0);
        }
    }

    /// <summary>Every file under the folder goes (no filter), empty folders deepest first, then the folder itself.</summary>
    private static void CleanWholeFolder(ApprovedItem item, string path, CleanupExecutionContext context,
        ExecutorSupport.Tally tally, ExecutorSupport.ProgressThrottle throttle, IProgress<ActionProgress> progress,
        string ruleId, CancellationToken stopToken)
    {
        if (!Directory.Exists(path))
        {
            tally.AddSkip(item.Path, SkipReason.NotFound, null, countAsItem: true);
            return;
        }

        var folderTally = new ExecutorSupport.Tally();
        ExecutorSupport.CleanDirectory(path, recurse: true, matches: null, removeEmptyFolders: true,
            context, folderTally, throttle, progress, ruleId, stopToken);

        tally.MergeFolder(folderTally);
        if (folderTally.Cancelled)
        {
            return;
        }

        DeleteOutcome removal = context.Deleter.DeleteEmptyDirectory(path, [path], DeleteIntent.WholeFolderRoot);
        if (removal.Deleted)
        {
            tally.AddDoneItem(item, 0);
        }
        else if (removal.Reason is { } reason)
        {
            tally.AddSkip(item.Path, reason, removal.Detail, countAsItem: true);
        }
        else
        {
            tally.CountItemSkipped(); // Still has contents, for example links that were left in place.
        }
    }

    private static bool TryNormalize(string path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        try
        {
            normalized = PathUtil.Normalize(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
