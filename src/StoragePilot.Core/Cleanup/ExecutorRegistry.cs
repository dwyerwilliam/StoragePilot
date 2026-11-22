using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Maps each ActionType to its executor (TECHNICAL_SPEC 15.2).</summary>
public sealed class ExecutorRegistry
{
    private readonly Dictionary<ActionType, ICleanupExecutor> _byType = new();

    /// <summary>Throws InvalidOperationException if two executors share an ActionType.</summary>
    public ExecutorRegistry(IEnumerable<ICleanupExecutor> executors)
    {
        ArgumentNullException.ThrowIfNull(executors);
        foreach (ICleanupExecutor executor in executors)
        {
            if (!_byType.TryAdd(executor.Type, executor))
            {
                throw new InvalidOperationException($"Two cleanup executors handle {executor.Type}.");
            }
        }
    }

    public ICleanupExecutor? Find(ActionType type) => _byType.TryGetValue(type, out ICleanupExecutor? executor) ? executor : null;
}
