using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class DeleteMatchingFilesExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    private static TargetDefinition TempTarget(int minAgeDays, params string[] include) =>
        new() { Path = "{Temp}", Include = include.Length == 0 ? ["*"] : include, MinAgeDays = minAgeDays };

    private static string TempFolder(TestSandbox sandbox) =>
        sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");

    private static async Task<ActionResult> Run(TestSandbox sandbox, RuleDefinition rule, CleanupExecutionContext context, UserProfileInfo profile)
    {
        var executor = new DeleteMatchingFilesExecutor(FsTestHelpers.Log);
        return await executor.ExecuteAsync(FsTestHelpers.UserAction(rule, profile), rule, context, NoProgress, CancellationToken.None);
    }

    [Fact]
    public async Task DeleteMatchingFiles_DeletesOnlyMatchingOldFiles()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string temp = TempFolder(sandbox);
        DateTime old = DateTime.UtcNow.AddDays(-10);
        string oldTmp = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\old.tmp", 10, old, old);
        string freshTmp = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\fresh.tmp", 10);
        string oldLog = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\old.log", 10, old, old);
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-temp", ActionType.DeleteMatchingFiles, TempTarget(7, "*.tmp"));
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, FsTestHelpers.SandboxProfile(sandbox));
        HashSet<string> before = FsTestHelpers.Snapshot(sandbox);

        ActionResult result = await Run(sandbox, rule, context, FsTestHelpers.SandboxProfile(sandbox));

        FsTestHelpers.AssertRemovedOnlyInside(sandbox, before);
        Assert.False(File.Exists(oldTmp));
        Assert.True(File.Exists(freshTmp));
        Assert.True(File.Exists(oldLog));
        Assert.Equal(1, result.ItemsDone);
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
        Assert.True(Directory.Exists(temp));
    }

    [Fact]
    public async Task DeleteMatchingFiles_KeepsTargetRoot()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string temp = TempFolder(sandbox);
        sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\a.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-temp", ActionType.DeleteMatchingFiles, TempTarget(0));
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, FsTestHelpers.SandboxProfile(sandbox));

        await Run(sandbox, rule, context, FsTestHelpers.SandboxProfile(sandbox));

        Assert.True(Directory.Exists(temp));
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp));
    }

    [Fact]
    public async Task DeleteMatchingFiles_RemovesEmptySubfolders()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string temp = TempFolder(sandbox);
        string sub = sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp\\sub\\deeper");
        sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\sub\\deeper\\a.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-temp", ActionType.DeleteMatchingFiles, TempTarget(7));
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, FsTestHelpers.SandboxProfile(sandbox));

        await Run(sandbox, rule, context, FsTestHelpers.SandboxProfile(sandbox));

        Assert.False(Directory.Exists(sub));
        Assert.False(Directory.Exists(Path.GetDirectoryName(sub)));
        Assert.True(Directory.Exists(temp));
    }

    [Fact]
    public async Task DeleteMatchingFiles_SkipsLockedFileAsInUse()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        TempFolder(sandbox);
        string locked = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\busy.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        using FileStream held = sandbox.LockFile(locked);
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-temp", ActionType.DeleteMatchingFiles, TempTarget(7, "*.tmp"));
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, FsTestHelpers.SandboxProfile(sandbox));

        ActionResult result = await Run(sandbox, rule, context, FsTestHelpers.SandboxProfile(sandbox));

        Assert.True(File.Exists(locked));
        Assert.Equal(1, result.SkipCounts[SkipReason.InUse]);
        Assert.Equal(ActionOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task DeleteMatchingFiles_NeverDeletesThroughJunction()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        TempFolder(sandbox);
        string precious = sandbox.CreateDirectory("Precious");
        string keep = sandbox.CreateFile("Precious\\keep.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        sandbox.CreateJunction("Users\\dana\\AppData\\Local\\Temp\\link", precious);
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-temp", ActionType.DeleteMatchingFiles, TempTarget(0, "*.tmp"));
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, FsTestHelpers.SandboxProfile(sandbox));

        await Run(sandbox, rule, context, FsTestHelpers.SandboxProfile(sandbox));

        Assert.True(File.Exists(keep));
        Assert.True(Directory.Exists(precious));
    }

    [Fact]
    public async Task DeleteMatchingFiles_DryRunDeletesNothing()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        TempFolder(sandbox);
        string old = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\old.tmp", 10, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10));
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-temp", ActionType.DeleteMatchingFiles, TempTarget(7, "*.tmp"));
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, FsTestHelpers.SandboxProfile(sandbox), dryRun: true);

        ActionResult result = await Run(sandbox, rule, context, FsTestHelpers.SandboxProfile(sandbox));

        Assert.True(File.Exists(old));
        Assert.Equal(1, result.ItemsDone);
    }
}
