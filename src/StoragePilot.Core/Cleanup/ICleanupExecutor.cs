using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Runs one kind of action (TECHNICAL_SPEC 15.5). One executor per ActionType.</summary>
public interface ICleanupExecutor
{
    ActionType Type { get; }

    Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken);
}
