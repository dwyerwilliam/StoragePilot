namespace StoragePilot.Core.Cleanup;

/// <summary>Phase 7 only: machine actions do not run yet. Phase 8 deletes this class (TECHNICAL_SPEC 15.2).</summary>
public sealed class PendingMachineActionHost : IMachineActionHost
{
    public Task<IReadOnlyList<ActionResult>> RunAsync(IReadOnlyList<CleanupAction> actions, CleanupPlan plan,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        IReadOnlyList<ActionResult> results = actions
            .Select(action => new ActionResult
            {
                RuleId = action.RuleId,
                Outcome = ActionOutcome.NotRun,
                Message = "Needs administrator.",
            })
            .ToList();
        return Task.FromResult(results);
    }
}
