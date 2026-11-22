using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Moves the user's approved files to the Recycle Bin (TECHNICAL_SPEC 15.6.2). The shared logic lives in
/// DeleteItemsExecutor; this class only chooses the Recycle Bin path. The Recycle Bin exists only in the UI process.</summary>
public sealed class RecycleItemsExecutor : ICleanupExecutor
{
    private readonly Serilog.ILogger _log;

    public RecycleItemsExecutor(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public ActionType Type => ActionType.RecycleItems;

    public Task<ActionResult> ExecuteAsync(CleanupAction action, RuleDefinition rule, CleanupExecutionContext context,
        IProgress<ActionProgress> progress, CancellationToken stopToken) =>
        Task.Run(() => DeleteItemsExecutor.ExecuteApprovedItems(action, rule, context, progress, stopToken, recycle: true, _log),
            CancellationToken.None);
}
