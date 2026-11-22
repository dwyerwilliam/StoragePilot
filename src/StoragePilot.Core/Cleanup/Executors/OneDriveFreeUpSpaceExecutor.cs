using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using StoragePilot.Core.Native;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;
using static StoragePilot.Core.Native.Win32Constants;

namespace StoragePilot.Core.Cleanup;

/// <summary>Frees local space for hydrated OneDrive files by unpinning them (TECHNICAL_SPEC 15.6.8). It deletes nothing, so it
/// does not use FileDeleter. It never dehydrates a placeholder: only the sync provider does that.</summary>
public sealed class OneDriveFreeUpSpaceExecutor : ICleanupExecutor
{
    private const string OneDriveMessage = "OneDrive frees this space over the next few minutes.";

    private readonly Serilog.ILogger _log;

    public OneDriveFreeUpSpaceExecutor(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public ActionType Type => ActionType.OneDriveFreeUpSpace;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.Run(() => Execute(action, rule, context, progress, stopToken), CancellationToken.None);

    private ActionResult Execute(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        if (context.Environment.IsOverTheShoulder)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs the signed-in user.");
        }

        if (!rule.Action.Parameters.TryGetValue("minDaysSinceWrite", out string? text)
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int minDays)
            || minDays < 1)
        {
            _log.Error("Rule {RuleId} has no valid minDaysSinceWrite parameter.", rule.Id);
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.Failed, clock.Elapsed, "This rule is set up incorrectly.");
        }

        IReadOnlyList<ApprovedItem> items = action.ApprovedItems ?? [];
        if (items.Count == 0)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NothingToDo, clock.Elapsed);
        }

        // Approved items must sit inside one of the interactive user's OneDrive folders (15.6.8 step 2).
        var oneDriveRoots = context.Environment.OneDriveAccounts
            .Select(account => TryNormalize(account.UserFolder))
            .OfType<string>()
            .ToList();
        var exclusions = context.UserExclusions
            .Select(TryNormalize)
            .OfType<string>()
            .ToList();
        long cutoffFileTime = context.NowUtc.AddDays(-minDays).ToFileTimeUtc();

        var tally = new ExecutorSupport.Tally();
        var throttle = new ExecutorSupport.ProgressThrottle();
        foreach (ApprovedItem item in items)
        {
            if (stopToken.IsCancellationRequested)
            {
                tally.Cancelled = true;
                break;
            }

            string? path = TryNormalize(item.Path);
            if (path is null || !oneDriveRoots.Any(root => PathUtil.IsSameOrUnder(path, root)))
            {
                tally.AddSkip(item.Path, SkipReason.Protected, "Outside your OneDrive folders", countAsItem: true);
                continue;
            }

            if (!Directory.Exists(path))
            {
                tally.AddSkip(item.Path, SkipReason.NotFound, null, countAsItem: true);
                continue;
            }

            foreach (WalkedFile file in SafeTreeWalker.EnumerateFiles(path, recurse: true, allowCloudFolders: true, stopToken))
            {
                if (stopToken.IsCancellationRequested)
                {
                    tally.Cancelled = true;
                    break;
                }

                if (!Qualifies(file, cutoffFileTime, exclusions))
                {
                    continue;
                }

                if (context.DryRun)
                {
                    tally.CountDone(file.Allocated);
                }
                else
                {
                    int hresult = UnpinFile(file.FullPath);
                    if (hresult == 0)
                    {
                        tally.CountDone(file.Allocated);
                    }
                    else
                    {
                        tally.AddSkip(file.FullPath, SkipReason.Other, $"Windows returned 0x{hresult:X8}.", countAsItem: true);
                    }
                }

                throttle.Report(progress, rule.Id, tally.ItemsDone, -1, tally.BytesFreed, file.FullPath, force: false);
            }

            if (tally.Cancelled)
            {
                break;
            }
        }

        // BytesFreed here is the bytes requested to be freed. The session's measured free-space delta is the real figure.
        return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed, OneDriveMessage);
    }

    /// <summary>Hydrated, not pinned, not already free, old enough by the newer of creation and last write, not excluded.
    /// Files with unknown times are never chosen.</summary>
    private static bool Qualifies(WalkedFile file, long cutoffFileTime, IReadOnlyList<string> exclusions)
    {
        uint attributes = file.Attributes;
        if ((attributes & (FILE_ATTRIBUTE_OFFLINE | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS)) != 0)
        {
            return false;
        }

        if ((attributes & FILE_ATTRIBUTE_PINNED) != 0 || file.Allocated <= 0)
        {
            return false;
        }

        long newest = Math.Max(file.CreationFileTime, file.LastWriteFileTime);
        if (newest == 0 || newest > cutoffFileTime)
        {
            return false;
        }

        return !exclusions.Any(exclusion => PathUtil.IsSameOrUnder(file.FullPath, exclusion));
    }

    /// <summary>Opens the file for attributes only and sets the pin state to unpinned. Returns the HRESULT.</summary>
    private static int UnpinFile(string fullPath)
    {
        using SafeFileHandle handle = NativeMethods.CreateFileW(
            PathUtil.ToLongPathForm(fullPath),
            FILE_READ_ATTRIBUTES | FILE_WRITE_ATTRIBUTES,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int win32 = Marshal.GetLastPInvokeError();
            return unchecked((int)(0x80070000u | (uint)win32));
        }

        return NativeMethods.CfSetPinState(handle, CF_PIN_STATE_UNPINNED, CF_SET_PIN_FLAG_NONE, IntPtr.Zero);
    }

    private static string? TryNormalize(string path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        try
        {
            return PathUtil.Normalize(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
