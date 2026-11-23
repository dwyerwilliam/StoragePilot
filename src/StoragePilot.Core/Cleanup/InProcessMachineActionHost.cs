namespace StoragePilot.Core.Cleanup;

/// <summary>The machine host for elevated sessions and the worker's own runner (TECHNICAL_SPEC 15.2). The runner never calls
/// it when elevated, so if it is called anyway it runs nothing and every action fails.</summary>
public sealed class InProcessMachineActionHost : IMachineActionHost
{
    private readonly Serilog.ILogger _log;

    public InProcessMachineActionHost(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public Task<IReadOnlyList<ActionResult>> RunAsync(IReadOnlyList<CleanupAction> actions, CleanupPlan plan,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _log.Error("The machine host was called for {Count} actions. They should have run directly, so none were run.", actions.Count);
        IReadOnlyList<ActionResult> results = actions
            .Select(action => new ActionResult
            {
                RuleId = action.RuleId,
                Outcome = ActionOutcome.Failed,
                Message = "Machine actions should have run directly.",
            })
            .ToList();
        return Task.FromResult(results);
    }
}
