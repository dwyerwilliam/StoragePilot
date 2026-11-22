namespace StoragePilot.Core.Cleanup;

public interface IMachineActionHost
{
    /// <summary>Runs machine-scope actions: in-process when elevated, or through the elevated worker.</summary>
    Task<IReadOnlyList<ActionResult>> RunAsync(IReadOnlyList<CleanupAction> actions, CleanupPlan plan,
        IProgress<ActionProgress> progress, CancellationToken stopToken);
}
