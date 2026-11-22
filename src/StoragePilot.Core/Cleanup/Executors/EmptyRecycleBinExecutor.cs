using System.Diagnostics;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Empties the Recycle Bin of the system drive (TECHNICAL_SPEC 15.6.10). It runs on the calling thread, which is the
/// UI's STA thread, because the shell call needs the owner window.</summary>
public sealed class EmptyRecycleBinExecutor : ICleanupExecutor
{
    private readonly Serilog.ILogger _log;

    public EmptyRecycleBinExecutor(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public ActionType Type => ActionType.EmptyRecycleBin;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.FromResult(Execute(rule, context));

    private ActionResult Execute(RuleDefinition rule, CleanupExecutionContext context)
    {
        var clock = Stopwatch.StartNew();
        if (context.Environment.IsOverTheShoulder)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs the signed-in user.");
        }

        RecycleBin? bin = context.RecycleBin;
        if (bin is null)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Not available in this process.");
        }

        string driveRoot = PathUtil.SystemDriveRoot;
        try
        {
            (long bytes, long items) = bin.Query(driveRoot);
            if (items == 0)
            {
                return ExecutorSupport.Simple(rule.Id, ActionOutcome.NothingToDo, clock.Elapsed);
            }

            if (!bin.Empty(driveRoot, context.OwnerWindow))
            {
                return ExecutorSupport.Simple(rule.Id, ActionOutcome.Failed, clock.Elapsed, "Windows couldn't empty the Recycle Bin.");
            }

            return new ActionResult
            {
                RuleId = rule.Id,
                Outcome = ActionOutcome.Succeeded,
                BytesFreed = bytes,
                ItemsDone = items,
                Duration = clock.Elapsed,
            };
        }
        catch (InvalidOperationException ex)
        {
            _log.Error(ex, "Reading the Recycle Bin failed.");
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.Failed, clock.Elapsed, "Windows couldn't read the Recycle Bin.");
        }
    }
}
