using System.Diagnostics;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Empties the Windows Update download cache while its services are paused (TECHNICAL_SPEC 15.6.4). The services
/// that were running are always started again in finally, even when the delete step throws.</summary>
public sealed class WindowsUpdateCacheExecutor : ICleanupExecutor
{
    private static readonly string[] Services = ["wuauserv", "bits"];
    private static readonly TimeSpan ServiceTimeout = TimeSpan.FromSeconds(60);

    private readonly IServiceControl _services;
    private readonly Serilog.ILogger _log;

    public WindowsUpdateCacheExecutor(IServiceControl services, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(log);
        _services = services;
        _log = log;
    }

    /// <summary>Test seam (15.6.4). When set, it runs instead of the real delete step, inside the same try.</summary>
    internal Action? DeleteStepOverride { get; init; }

    public ActionType Type => ActionType.WindowsUpdateCache;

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

        var running = Services.Where(name => _services.GetState(name) == ServiceState.Running).ToList();

        bool restarted = true;
        ActionResult result;
        try
        {
            result = PauseAndClean(rule, context, progress, stopToken, running, clock);
        }
        finally
        {
            // Runs on success, on a failed stop and when the delete step throws (FR acceptance 11). A return is not allowed here,
            // so the outcome of the restart is kept and applied below.
            restarted = RestartServices(running);
        }

        if (restarted)
        {
            return result;
        }

        _log.Error("A Windows Update service did not restart after the cleanup of {RuleId}.", rule.Id);
        return result with { Message = "Windows Update will restart automatically when it's needed." };
    }

    private ActionResult PauseAndClean(RuleDefinition rule, CleanupExecutionContext context, IProgress<ActionProgress> progress,
        CancellationToken stopToken, IReadOnlyList<string> running, Stopwatch clock)
    {
        foreach (string name in running)
        {
            if (!_services.Stop(name, ServiceTimeout))
            {
                return ExecutorSupport.Simple(rule.Id, ActionOutcome.Failed, clock.Elapsed,
                    "Couldn't pause Windows Update. Try again later.");
            }
        }

        return CleanDownloads(rule, context, progress, stopToken, clock);
    }

    private ActionResult CleanDownloads(RuleDefinition rule, CleanupExecutionContext context, IProgress<ActionProgress> progress,
        CancellationToken stopToken, Stopwatch clock)
    {
        var tally = new ExecutorSupport.Tally();
        var throttle = new ExecutorSupport.ProgressThrottle();
        if (DeleteStepOverride is { } step)
        {
            step();
        }
        else
        {
            foreach (ExecutorSupport.ResolvedTarget resolved in ExecutorSupport.ResolveRoots(rule, null, context, _log))
            {
                // Files under Download, then empty subfolders deepest first. The Download folder itself is kept (15.6.4).
                ExecutorSupport.CleanDirectory(resolved.Root, recurse: true, matches: null, removeEmptyFolders: true,
                    context, tally, throttle, progress, rule.Id, stopToken);
            }
        }

        return ExecutorSupport.ToResult(rule.Id, tally, clock.Elapsed);
    }

    /// <summary>Starts every service that was running before. Returns false when one could not be started.</summary>
    private bool RestartServices(IReadOnlyList<string> running)
    {
        bool allStarted = true;
        foreach (string name in running)
        {
            if (!_services.Start(name, ServiceTimeout))
            {
                _log.Error("The service {Service} could not be started again.", name);
                allStarted = false;
            }
        }

        return allStarted;
    }
}
