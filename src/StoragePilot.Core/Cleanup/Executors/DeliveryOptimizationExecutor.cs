using System.Diagnostics;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Model;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Clears the Delivery Optimization cache with Windows' own cmdlet (TECHNICAL_SPEC 15.6.5). The result comes from the
/// exit code and the free-space change only; the tool's output is never parsed (G-12).</summary>
public sealed class DeliveryOptimizationExecutor : ICleanupExecutor
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(15);

    private readonly ISystemToolRunner _tools;
    private readonly Serilog.ILogger _log;

    public DeliveryOptimizationExecutor(ISystemToolRunner tools, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(log);
        _tools = tools;
        _log = log;
    }

    public ActionType Type => ActionType.DeliveryOptimizationCache;

    public async Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var clock = Stopwatch.StartNew();
        if (!context.Environment.IsElevated)
        {
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.NotRun, clock.Elapsed, "Needs administrator.");
        }

        string powerShell = Path.Join(System.Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        string[] arguments =
        [
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "Delete-DeliveryOptimizationCache -Force",
        ];

        long freeBefore = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;
        ToolResult tool = await _tools.RunAsync(powerShell, arguments, RunTimeout, CancellationToken.None);
        long freeAfter = VolumeInfo.Read(PathUtil.SystemDriveRoot).FreeBytes;

        if (tool.TimedOut || tool.ExitCode != 0)
        {
            _log.Warning("Delete-DeliveryOptimizationCache ended with exit code {ExitCode} (timed out: {TimedOut}).",
                tool.ExitCode, tool.TimedOut);
            return ExecutorSupport.Simple(rule.Id, ActionOutcome.Failed, clock.Elapsed,
                "Windows couldn't clear the Delivery Optimization cache.");
        }

        return new ActionResult
        {
            RuleId = rule.Id,
            Outcome = ActionOutcome.Succeeded,
            BytesFreed = Math.Max(0, freeAfter - freeBefore),
            Duration = clock.Elapsed,
        };
    }
}
