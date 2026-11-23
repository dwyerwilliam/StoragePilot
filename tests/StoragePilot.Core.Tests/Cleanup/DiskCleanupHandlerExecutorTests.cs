using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class DiskCleanupHandlerExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    [Fact]
    public async Task DiskCleanupHandler_ClearsFlagsWhenToolThrows()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var registry = new FakeRegistryWriter();
        registry.Handlers.AddRange(new[] { "Previous Installations", "Temporary Setup Files", "Downloads" });
        var tools = new FakeSystemToolRunner { ThrowOnRun = new IOException("test") };
        var executor = new DiskCleanupHandlerExecutor(registry, tools, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.previous-windows", ActionType.DiskCleanupHandlers,
            new Dictionary<string, string> { ["handlers"] = "Previous Installations|Temporary Setup Files" });
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.DiskCleanupHandlers,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        await Assert.ThrowsAsync<IOException>(() => executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None));

        // Both requested handlers were flagged during the run, and no flag is left afterwards.
        Assert.Equal(new[] { "Previous Installations", "Temporary Setup Files" }, registry.EverFlagged);
        Assert.Empty(registry.Flagged);
        Assert.Single(tools.Executables);
    }

    [Fact]
    public async Task DiskCleanupHandler_FlagsOnlyInstalledHandlers()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var registry = new FakeRegistryWriter();
        registry.Handlers.AddRange(new[] { "Previous Installations", "Downloads" });
        var tools = new FakeSystemToolRunner();
        var executor = new DiskCleanupHandlerExecutor(registry, tools, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.previous-windows", ActionType.DiskCleanupHandlers,
            new Dictionary<string, string> { ["handlers"] = "Previous Installations|Temporary Setup Files" });
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.DiskCleanupHandlers,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        // "Temporary Setup Files" is not on this build, so only the first handler is flagged and cleanmgr runs once.
        Assert.Equal(new[] { "Previous Installations" }, registry.EverFlagged);
        Assert.Empty(registry.Flagged);
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
        Assert.Equal("/sagerun:7391", Assert.Single(tools.ArgumentLists)[0]);
    }
}
