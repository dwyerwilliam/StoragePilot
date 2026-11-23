using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

/// <summary>Exit-code handling of the system tool executors. The tools are fakes, so nothing is started.</summary>
public sealed class ToolExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    [Theory]
    [InlineData(0, ActionOutcome.Succeeded, null)]
    [InlineData(3010, ActionOutcome.Succeeded, "Restart your PC to finish.")]
    [InlineData(1, ActionOutcome.Failed, "Windows couldn't finish the component store cleanup.")]
    public async Task DismComponentCleanup_ReadsExitCodes(int exitCode, ActionOutcome expected, string? message)
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var tools = new FakeSystemToolRunner { ExitCode = exitCode };
        var executor = new DismComponentCleanupExecutor(tools, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.component-store", ActionType.DismComponentCleanup);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.DismComponentCleanup,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.Equal(expected, result.Outcome);
        Assert.Equal(message, result.Message);
        Assert.EndsWith("Dism.exe", Assert.Single(tools.Executables), StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<string> arguments = Assert.Single(tools.ArgumentLists);
        Assert.Contains("/StartComponentCleanup", arguments);
        Assert.DoesNotContain("/ResetBase", arguments);
    }

    [Theory]
    [InlineData(0, ActionOutcome.Succeeded)]
    [InlineData(1, ActionOutcome.Failed)]
    public async Task DeliveryOptimization_ReadsExitCodes(int exitCode, ActionOutcome expected)
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var tools = new FakeSystemToolRunner { ExitCode = exitCode };
        var executor = new DeliveryOptimizationExecutor(tools, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.delivery-optimization", ActionType.DeliveryOptimizationCache);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.DeliveryOptimizationCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.Equal(expected, result.Outcome);
        Assert.EndsWith("powershell.exe", Assert.Single(tools.Executables), StringComparison.OrdinalIgnoreCase);
    }
}
