using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Rules;

public sealed record PreconditionResult(bool Satisfied, string? BlockReason);

/// <summary>Checks whether a rule can run right now (§12.6). The first failing check wins.</summary>
public sealed class PreconditionChecker
{
    private const string TiWorkerProcess = "TiWorker";
    private const string RebootPendingKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending";
    private const string RebootRequiredKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";

    private readonly ISystemProbe _probe;

    public PreconditionChecker(ISystemProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
    }

    public PreconditionResult Check(RuleDefinition rule, EnvironmentInfo env)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(env);
        PreconditionDefinition preconditions = rule.Preconditions;

        // 1. Programs that must be closed.
        foreach (ProcessRequirement requirement in preconditions.ProcessesNotRunning)
        {
            if (_probe.IsProcessRunning(requirement.Name))
            {
                return Blocked($"Close {requirement.DisplayName}, then click Retry.");
            }
        }

        // 2. Windows Update must be idle.
        if (preconditions.WindowsUpdateIdle && IsWindowsUpdateBusy())
        {
            return Blocked("Windows Update is installing or waiting for a restart. Restart your PC, then scan again.");
        }

        // 3. Disk Cleanup must exist on this PC.
        if (preconditions.RequiresCleanmgr && !env.CleanmgrAvailable)
        {
            return Blocked("Disk Cleanup isn't available on this PC. Use Settings › System › Storage › Temporary files instead.");
        }

        // 4. Some actions only make sense for the signed-in user.
        if (preconditions.RequiresInteractiveUserProcess && env.IsOverTheShoulder)
        {
            return Blocked("This can only be done by the signed-in user. Ask them to run Storage Pilot without administrator rights.");
        }

        return new PreconditionResult(true, null);
    }

    private bool IsWindowsUpdateBusy() =>
        _probe.IsProcessRunning(TiWorkerProcess)
        || _probe.HklmKeyExists(RebootPendingKey)
        || _probe.HklmKeyExists(RebootRequiredKey);

    private static PreconditionResult Blocked(string reason) => new(false, reason);
}
