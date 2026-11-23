using System.Diagnostics;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Model;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Removes superseded component versions with DISM's StartComponentCleanup (TECHNICAL_SPEC 15.6.7). Exit codes decide
/// the outcome. /ResetBase, /SPSuperseded and /RestoreHealth are never added.</summary>
public sealed class DismComponentCleanupExecutor : ICleanupExecutor
{
    private const int ExitSucceeded = 0;
    private const int ExitRestartRequired = 3010;

    private readonly ISystemToolRunner _tools;
    private readonly Serilog.ILogger _log;

    public DismComponentCleanupExecutor(ISystemToolRunner tools, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(log);
        _tools = tools;
        _log = log;
    }

    public ActionType Type => ActionType.DismComponentCleanup;

    public async Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        if (!context.Environment.IsElevated)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs administrator.");
        }

        // The stop token is not passed on purpose: DISM must not be interrupted once it has started.
        long freeBefore = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
        ToolResult tool = await _tools.RunAsync(Path.Join(System.Environment.SystemDirectory, "Dism.exe"),
            ["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/NoRestart"], Timeout.InfiniteTimeSpan, CancellationToken.None);
        long freeAfter = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
        long freed = Math.Max(0, freeAfter - freeBefore);

        if (tool.ExitCode is ExitSucceeded or ExitRestartRequired && !tool.TimedOut)
        {
            return new ActionResult
            {
                RuleId = rule.Id,
                Outcome = ActionOutcome.Succeeded,
                BytesFreed = freed,
                Message = tool.ExitCode == ExitRestartRequired ? "Restart your PC to finish." : null,
                Duration = clock.Elapsed,
            };
        }

        _log.Warning("DISM ended with exit code {ExitCode}.", tool.ExitCode);
        return new ActionResult
        {
            RuleId = rule.Id,
            Outcome = ActionOutcome.Failed,
            BytesFreed = freed,
            Message = "Windows couldn't finish the component store cleanup.",
            Duration = clock.Elapsed,
        };
    }
}
