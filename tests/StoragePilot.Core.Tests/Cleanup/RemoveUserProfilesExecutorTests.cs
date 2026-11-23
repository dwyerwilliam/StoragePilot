using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class RemoveUserProfilesExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    [Fact]
    public async Task RemoveProfiles_ProtectedBySid()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var remover = new FakeProfileRemover();
        remover.Candidates.Add(new RemovableProfile("S-1-5-21-1-1-1-2001", "old1", @"C:\Users\old1", DateTime.UtcNow.AddDays(-200)));
        var executor = new RemoveUserProfilesExecutor(remover, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.stale-profiles", ActionType.RemoveUserProfiles,
            new Dictionary<string, string> { ["minDaysUnused"] = "90" });
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true,
            policy: new PolicySettings { ProtectedProfiles = ["S-1-5-21-1-1-1-2001"] });
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.RemoveUserProfiles,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
            ApprovedItems = new[]
            {
                new ApprovedItem(FindingItemKind.Profile, @"C:\Users\old1", 500, 500, 0, "S-1-5-21-1-1-1-2001"),
            },
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        // A protected SID is never removed, even though the profile is otherwise old enough.
        Assert.Empty(remover.RemovedSids);
        Assert.Equal(0, result.ItemsDone);
        Assert.Equal(SkipReason.ChangedSinceScan, Assert.Single(result.SkippedSamples).Reason);
    }

    [Fact]
    public async Task RemoveProfiles_SkipsNoLongerEligible()
    {
        using var sandbox = new TestSandbox();
        var profile = FsTestHelpers.SandboxProfile(sandbox);
        var remover = new FakeProfileRemover();
        remover.Candidates.Add(new RemovableProfile("S-1-5-21-1-1-1-2001", "old1", @"C:\Users\old1", DateTime.UtcNow.AddDays(-200)));
        var executor = new RemoveUserProfilesExecutor(remover, FsTestHelpers.Log);
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.stale-profiles", ActionType.RemoveUserProfiles,
            new Dictionary<string, string> { ["minDaysUnused"] = "90" });
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile, elevated: true);
        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = ActionType.RemoveUserProfiles,
            Scope = RuleScope.Machine,
            DeleteMode = DeleteMode.Permanent,
            ApprovedItems = new[]
            {
                new ApprovedItem(FindingItemKind.Profile, @"C:\Users\old1", 500, 500, 0, "S-1-5-21-1-1-1-2001"),
                new ApprovedItem(FindingItemKind.Profile, @"C:\Users\gone", 300, 300, 0, "S-1-5-21-1-1-1-2002"),
            },
        };

        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        // Only the profile that is still a candidate is removed. The other one changed since the scan and is skipped.
        Assert.Equal(new[] { "S-1-5-21-1-1-1-2001" }, remover.RemovedSids);
        Assert.Equal(1, result.ItemsDone);
        Assert.Equal(500, result.BytesFreed);
        Assert.Equal(SkipReason.ChangedSinceScan, Assert.Single(result.SkippedSamples).Reason);
    }
}
