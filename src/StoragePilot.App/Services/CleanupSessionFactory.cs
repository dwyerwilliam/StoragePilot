using Serilog;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Worker;

namespace StoragePilot.App.Services;

/// <summary>The objects one cleanup session needs (TECHNICAL_SPEC 18.3).</summary>
public sealed record CleanupSession(CleanupRunner Runner, CleanupExecutionContext Context);

/// <summary>Builds the per-session objects that depend on the detected environment (TECHNICAL_SPEC 18.3). A new guard is made
/// for every session, because its link cache lives for one session only.</summary>
public sealed class CleanupSessionFactory
{
    private readonly IKnownPaths _paths;
    private readonly PolicySettings _policy;
    private readonly RuleCatalog _catalog;
    private readonly ExecutorRegistry _executors;
    private readonly PreconditionChecker _preconditions;
    private readonly RecycleBin _recycleBin;
    private readonly AuditLog _audit;
    private readonly SettingsService _settings;
    private readonly ILogger _log;

    public CleanupSessionFactory(IKnownPaths paths, PolicySettings policy, RuleCatalog catalog, ExecutorRegistry executors,
                                 PreconditionChecker preconditions, RecycleBin recycleBin, AuditLog audit,
                                 SettingsService settings, ILogger log)
    {
        _paths = paths;
        _policy = policy;
        _catalog = catalog;
        _executors = executors;
        _preconditions = preconditions;
        _recycleBin = recycleBin;
        _audit = audit;
        _settings = settings;
        _log = log;
    }

    /// <summary>A fresh guard, deleter, resolver, expander, context and runner. ownerWindow is the main window handle.</summary>
    public CleanupSession Create(EnvironmentInfo env, IntPtr ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(env);
        UserSettings settings = _settings.Current;
        PathSafetyGuard guard = CreateGuard(env, settings);
        var tokens = new PathTokenResolver(_paths, env.OneDriveAccounts);
        var targets = new TargetExpander(_log);
        var context = new CleanupExecutionContext
        {
            Environment = env,
            Paths = _paths,
            Policy = _policy,
            Tokens = tokens,
            Targets = targets,
            Guard = guard,
            Deleter = new FileDeleter(guard, dryRun: false, _log),
            RecycleBin = _recycleBin,
            UserExclusions = settings.Exclusions.ToList(),
            NowUtc = DateTime.UtcNow,
            OwnerWindow = ownerWindow,
            DryRun = false,
        };

        // Rule overrides (18.6.1) are applied once per session, so the executors see the same rules the evaluator used.
        var effective = new RuleCatalog(_catalog.Rules
            .Select(rule => RuleOverrides.Apply(rule, settings.MinAgeOverrides, settings.LargeFileThresholdBytes))
            .ToList());

        // Phase 8: an elevated session runs machine actions in this process; otherwise they go to the elevated worker (16.1).
        IMachineActionHost machineHost = env.IsElevated
            ? new InProcessMachineActionHost(_log)
            : new WorkerClient(AppPaths.Work, _log);
        var runner = new CleanupRunner(_executors, effective, machineHost, _preconditions, _audit, _log);
        return new CleanupSession(runner, context);
    }

    /// <summary>A guard for Explore's manual Move to Recycle Bin (14.6).</summary>
    public PathSafetyGuard CreateManualGuard(EnvironmentInfo env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return CreateGuard(env, _settings.Current);
    }

    private PathSafetyGuard CreateGuard(EnvironmentInfo env, UserSettings settings)
    {
        var denyList = new DenyList(
            _paths,
            env.Profiles.Select(profile => profile.ProfilePath).ToList(),
            env.OneDriveAccounts.Select(account => account.UserFolder).ToList());
        return new PathSafetyGuard(denyList, _policy, settings.Exclusions.ToList(), _log);
    }
}
