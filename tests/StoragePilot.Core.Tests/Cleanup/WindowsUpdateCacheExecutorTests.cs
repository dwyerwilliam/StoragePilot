using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class WindowsUpdateCacheExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    [Fact]
    public async Task WindowsUpdateCache_RestartsServicesWhenDeletionThrows()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var services = new FakeServiceControl();
        services.States["wuauserv"] = ServiceState.Running;
        services.States["bits"] = ServiceState.Running;
        var executor = new WindowsUpdateCacheExecutor(services, FsTestHelpers.Log)
        {
            DeleteStepOverride = () => throw new IOException("test"),
        };
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.windows-update-cache", ActionType.WindowsUpdateCache);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.WindowsUpdateCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        await Assert.ThrowsAsync<IOException>(() => executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None));

        Assert.Equal(new[] { "wuauserv", "bits" }, services.StopCalls);
        Assert.Contains("wuauserv", services.StartCalls);
        Assert.Contains("bits", services.StartCalls);
    }

    [Fact]
    public async Task WindowsUpdateCache_DoesNotDeleteWhenStopFails()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var services = new FakeServiceControl { StopSucceeds = false };
        services.States["wuauserv"] = ServiceState.Running;
        services.States["bits"] = ServiceState.Stopped;
        bool deleteRan = false;
        var executor = new WindowsUpdateCacheExecutor(services, FsTestHelpers.Log)
        {
            DeleteStepOverride = () => deleteRan = true,
        };
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.windows-update-cache", ActionType.WindowsUpdateCache);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.WindowsUpdateCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.False(deleteRan);
        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Equal("Couldn't pause Windows Update. Try again later.", result.Message);
        Assert.Contains("wuauserv", services.StartCalls);
    }
}
