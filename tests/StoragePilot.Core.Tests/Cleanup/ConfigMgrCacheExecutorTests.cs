using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class ConfigMgrCacheExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    [Fact]
    public async Task ConfigMgrCache_DeletesOnlyUnreferencedOldElements()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        DateTime now = DateTime.UtcNow;
        var client = new FakeConfigMgrCacheClient();
        client.Elements.Add(new ConfigMgrCacheElement("old-unused", "ContentA", @"C:\Windows\ccmcache\1", 100 * 1024L, now.AddDays(-30), 0));
        client.Elements.Add(new ConfigMgrCacheElement("old-referenced", "ContentB", @"C:\Windows\ccmcache\2", 200 * 1024L, now.AddDays(-30), 1));
        client.Elements.Add(new ConfigMgrCacheElement("recent-unused", "ContentC", @"C:\Windows\ccmcache\3", 300 * 1024L, now.AddDays(-1), 0));
        var executor = new ConfigMgrCacheExecutor(client, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.configmgr-cache", ActionType.ConfigMgrCache,
            new Dictionary<string, string> { ["minDaysSinceReference"] = "7" });
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.ConfigMgrCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.Equal(new[] { "old-unused" }, client.DeletedIds);
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
        Assert.Equal(100 * 1024L, result.BytesFreed);
        Assert.Equal(1, result.ItemsDone);
    }

    [Fact]
    public async Task ConfigMgrCache_PolicyCannotLowerCatalogAge()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        DateTime now = DateTime.UtcNow;
        var client = new FakeConfigMgrCacheClient();
        client.Elements.Add(new ConfigMgrCacheElement("unused-3-days", "ContentA", @"C:\Windows\ccmcache\1", 100L, now.AddDays(-3), 0));
        client.Elements.Add(new ConfigMgrCacheElement("unused-10-days", "ContentB", @"C:\Windows\ccmcache\2", 200L, now.AddDays(-10), 0));
        var executor = new ConfigMgrCacheExecutor(client, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.configmgr-cache", ActionType.ConfigMgrCache,
            new Dictionary<string, string> { ["minDaysSinceReference"] = "7" });
        // Policy asks for 1 day. The catalog says 7, and policy may only raise the age (19.2).
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true,
            policy: new PolicySettings { ConfigMgrCacheMinDays = 1 });
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.ConfigMgrCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.Equal(new[] { "unused-10-days" }, client.DeletedIds);
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public async Task ConfigMgrCache_NotElevatedDeletesNothing()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var client = new FakeConfigMgrCacheClient();
        client.Elements.Add(new ConfigMgrCacheElement("old-unused", "ContentA", @"C:\Windows\ccmcache\1", 1024L, DateTime.UtcNow.AddDays(-30), 0));
        var executor = new ConfigMgrCacheExecutor(client, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.configmgr-cache", ActionType.ConfigMgrCache,
            new Dictionary<string, string> { ["minDaysSinceReference"] = "7" });
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: false);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.ConfigMgrCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.Empty(client.DeletedIds);
        Assert.Equal(ActionOutcome.NotRun, result.Outcome);
    }
}
