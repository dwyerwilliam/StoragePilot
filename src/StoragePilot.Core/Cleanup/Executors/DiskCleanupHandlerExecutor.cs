using System.Diagnostics;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Model;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Runs Windows Disk Cleanup for the requested handlers through StateFlags7391 (TECHNICAL_SPEC 15.6.6). The flags are
/// cleared before and after the run, so no stale flag can make a later cleanmgr run unexpected (pitfall 32).</summary>
public sealed class DiskCleanupHandlerExecutor : ICleanupExecutor
{
    private const string SageRunArgument = "/sagerun:7391";
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(120);

    private readonly IRegistryWriter _registry;
    private readonly ISystemToolRunner _tools;
    private readonly Serilog.ILogger _log;

    public DiskCleanupHandlerExecutor(IRegistryWriter registry, ISystemToolRunner tools, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(log);
        _registry = registry;
        _tools = tools;
        _log = log;
    }

    public ActionType Type => ActionType.DiskCleanupHandlers;

    public async Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        if (!context.Environment.IsElevated)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs administrator.");
        }

        if (!context.Environment.CleanmgrAvailable)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.Blocked, clock.Elapsed,
                "Disk Cleanup isn't available on this PC. Use Settings › System › Storage › Temporary files instead.");
        }

        string[] requested = rule.Action.Parameters["handlers"].Split('|', StringSplitOptions.RemoveEmptyEntries);
        IReadOnlyList<string> installed = _registry.GetVolumeCacheHandlerNames();
        try
        {
            // A clean slate: no handler may carry a flag from an earlier run or a crash.
            foreach (string handler in installed)
            {
                _registry.ClearStateFlag(handler);
            }

            var flagged = new List<string>();
            foreach (string handler in requested)
            {
                if (!installed.Any(name => PathUtil.PathEquals(name, handler)))
                {
                    _log.Warning("Disk Cleanup handler {Handler} is not on this build and is skipped.", handler);
                    continue;
                }

                _registry.SetStateFlag(handler);
                flagged.Add(handler);
            }

            if (flagged.Count == 0)
            {
                return ExecutorSupport.Simple(rule.Id, ActionOutcome.NothingToDo, clock.Elapsed);
            }

            long freeBefore = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
            ToolResult tool = await _tools.RunAsync(Path.Join(System.Environment.SystemDirectory, "cleanmgr.exe"),
                [SageRunArgument], RunTimeout, CancellationToken.None);
            long freeAfter = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
            long freed = Math.Max(0, freeAfter - freeBefore);

            if (tool.TimedOut || tool.ExitCode != 0)
            {
                _log.Warning("cleanmgr ended with exit code {ExitCode} (timed out: {TimedOut}).", tool.ExitCode, tool.TimedOut);
                return new ActionResult
                {
                    RuleId = rule.Id,
                    Outcome = ActionOutcome.Failed,
                    BytesFreed = freed,
                    Message = "Windows Disk Cleanup couldn't finish.",
                    Duration = clock.Elapsed,
                };
            }

            return new ActionResult
            {
                RuleId = rule.Id,
                Outcome = ActionOutcome.Succeeded,
                BytesFreed = freed,
                Duration = clock.Elapsed,
            };
        }
        finally
        {
            foreach (string handler in installed)
            {
                _registry.ClearStateFlag(handler);
            }
        }
    }
}
