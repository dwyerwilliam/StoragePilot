using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup;

/// <summary>Everything an executor needs for one session (TECHNICAL_SPEC 15.5). Built by CleanupSessionFactory in the app,
/// or manually in the worker and CLI.</summary>
public sealed class CleanupExecutionContext
{
    public required EnvironmentInfo Environment { get; init; }
    public required IKnownPaths Paths { get; init; }
    public required PolicySettings Policy { get; init; }
    public required PathTokenResolver Tokens { get; init; }
    public required TargetExpander Targets { get; init; }
    public required PathSafetyGuard Guard { get; init; }
    public required FileDeleter Deleter { get; init; }
    public RecycleBin? RecycleBin { get; init; }            // null in the worker
    public required IReadOnlyList<string> UserExclusions { get; init; }
    public required DateTime NowUtc { get; init; }
    public IntPtr OwnerWindow { get; init; }                // 0 in the worker / CLI
    public bool DryRun { get; init; }
}
