using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

/// <summary>Every test uses its own mutex name, so tests that run in parallel never share the semaphore.</summary>
public sealed class CleanupRunnerTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    private const string UserRuleId = "user.test-temp";
    private const string MachineRuleId = "machine.test-cache";

    private static string UniqueMutexName() => @"Local\SP.Test." + Guid.NewGuid().ToString("N");

    private static RuleDefinition UserRule() =>
        FsTestHelpers.UserRule(UserRuleId, ActionType.DeleteMatchingFiles,
            new TargetDefinition { Path = "{Temp}", Include = ["*.tmp"], MinAgeDays = 7 });

    private static RuleDefinition MachineRule() => new()
    {
        Id = MachineRuleId,
        Title = "Test machine rule",
        Summary = "Test.",
        Description = "Test.",
        WhySafe = "Test.",
        Consequence = "Test.",
        Safety = SafetyLevel.Safe,
        Scope = RuleScope.Machine,
        Category = StoragePilot.Core.Model.Category.CachesTemp,
        Action = new ActionDefinition { Type = ActionType.WindowsUpdateCache },
    };

    private static CleanupRunner CreateRunner(TestSandbox sandbox, RuleCatalog catalog, IMachineActionHost host, string mutexName)
    {
        var executors = new ExecutorRegistry(new ICleanupExecutor[]
        {
            new DeleteMatchingFilesExecutor(FsTestHelpers.Log),
            new DeleteItemsExecutor(FsTestHelpers.Log),
            new RecycleItemsExecutor(FsTestHelpers.Log),
            new EmptyRecycleBinExecutor(FsTestHelpers.Log),
            new OneDriveFreeUpSpaceExecutor(FsTestHelpers.Log),
        });
        var audit = new AuditLog(sandbox.PathOf("Audit"), null, FsTestHelpers.Log);
        return new CleanupRunner(executors, catalog, host, new PreconditionChecker(new FakeSystemProbe()), audit, FsTestHelpers.Log, mutexName);
    }

    private static CleanupPlan PlanOf(params CleanupAction[] actions) => new()
    {
        PlanId = Guid.NewGuid(),
        CreatedUtc = DateTime.UtcNow,
        CreatedBySid = "S-1-5-21-1-1-1-1000",
        TargetUserSid = "S-1-5-21-1-1-1-1000",
        Actions = actions,
    };

    [Fact]
    public async Task CleanupRunner_RunsUserBeforeMachine()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");
        string oldTmp = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\old.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        RuleDefinition userRule = UserRule();
        RuleDefinition machineRule = MachineRule();
        var catalog = new RuleCatalog([userRule, machineRule]);
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        bool userFileGoneWhenMachineRan = false;
        var host = new FakeMachineActionHost(() => userFileGoneWhenMachineRan = !File.Exists(oldTmp));
        CleanupRunner runner = CreateRunner(sandbox, catalog, host, UniqueMutexName());
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);

        // The machine action is first in the plan, so only the ordering rule can make the user action run first.
        CleanupPlan plan = PlanOf(
            new CleanupAction { RuleId = MachineRuleId, ActionType = ActionType.WindowsUpdateCache, Scope = RuleScope.Machine, DeleteMode = DeleteMode.Permanent },
            FsTestHelpers.UserAction(userRule, profile));

        HashSet<string> before = FsTestHelpers.Snapshot(sandbox);
        CleanupSessionResult session = await runner.RunAsync(plan, context, NoProgress, CancellationToken.None);

        FsTestHelpers.AssertRemovedOnlyInside(sandbox, before);
        Assert.Equal(1, host.CallCount);
        Assert.True(userFileGoneWhenMachineRan);
        Assert.Equal(ActionOutcome.NotRun, session.Results[0].Outcome);
        Assert.Equal(ActionOutcome.Succeeded, session.Results[1].Outcome);
    }

    [Fact]
    public async Task CleanupRunner_DisableElevationBlocksMachineActions()
    {
        using var sandbox = new TestSandbox();
        RuleDefinition machineRule = MachineRule();
        var catalog = new RuleCatalog([machineRule]);
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var host = new FakeMachineActionHost();
        CleanupRunner runner = CreateRunner(sandbox, catalog, host, UniqueMutexName());
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: false,
            policy: new PolicySettings { DisableElevation = true });
        CleanupPlan plan = PlanOf(new CleanupAction
        {
            RuleId = MachineRuleId,
            ActionType = ActionType.WindowsUpdateCache,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
        });

        CleanupSessionResult session = await runner.RunAsync(plan, context, NoProgress, CancellationToken.None);

        // The worker must never start for this session.
        Assert.Equal(0, host.CallCount);
        ActionResult result = Assert.Single(session.Results);
        Assert.Equal(ActionOutcome.NotRun, result.Outcome);
        Assert.Equal("Turned off by your organization.", result.Message);
    }

    [Fact]
    public async Task CleanupRunner_RejectsActionTypeMismatch()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");
        string oldTmp = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\old.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        RuleDefinition userRule = UserRule();
        var catalog = new RuleCatalog([userRule]);
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var host = new FakeMachineActionHost();
        CleanupRunner runner = CreateRunner(sandbox, catalog, host, UniqueMutexName());
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);

        // The action claims a different type than its rule. It must not run.
        CleanupAction mismatched = FsTestHelpers.UserAction(userRule, profile) with { ActionType = ActionType.EmptyRecycleBin };
        CleanupPlan plan = PlanOf(mismatched);

        CleanupSessionResult session = await runner.RunAsync(plan, context, NoProgress, CancellationToken.None);

        Assert.True(File.Exists(oldTmp));
        Assert.Equal(ActionOutcome.NotRun, Assert.Single(session.Results).Outcome);
    }

    [Fact]
    public async Task CleanupRunner_SecondSessionGetsNotRun()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");
        string oldTmp = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\old.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        RuleDefinition userRule = UserRule();
        var catalog = new RuleCatalog([userRule]);
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        string mutexName = UniqueMutexName();
        using var heldByFirstSession = new CleanupMutex(mutexName);
        Assert.True(heldByFirstSession.TryAcquire());

        CleanupRunner runner = CreateRunner(sandbox, catalog, new FakeMachineActionHost(), mutexName);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);
        CleanupPlan plan = PlanOf(FsTestHelpers.UserAction(userRule, profile));

        CleanupSessionResult session = await runner.RunAsync(plan, context, NoProgress, CancellationToken.None);

        Assert.True(File.Exists(oldTmp));
        ActionResult result = Assert.Single(session.Results);
        Assert.Equal(ActionOutcome.NotRun, result.Outcome);
        Assert.Equal("Another cleanup is in progress.", result.Message);
    }
}
