using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class DeleteItemsExecutorTests
{
    private static readonly Progress<ActionProgress> NoProgress = new(_ => { });

    private static RuleDefinition PerItemRule() =>
        FsTestHelpers.UserRule("user.test-items", ActionType.DeleteItems,
            new TargetDefinition { Path = "{Temp}", Include = ["*"], MinAgeDays = 0 });

    private static ApprovedItem FileItem(string path) =>
        new(FindingItemKind.File, path, new FileInfo(path).Length, new FileInfo(path).Length,
            new FileInfo(path).LastWriteTimeUtc.ToFileTimeUtc(), null);

    [Fact]
    public async Task DeleteItems_DeletesUnchangedApprovedFile()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");
        string file = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\approved.bin", 20);
        RuleDefinition rule = PerItemRule();
        UserProfileInfo profile = FsTestHelpers.SandboxProfile(sandbox);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);
        CleanupAction action = FsTestHelpers.UserAction(rule, profile, [FileItem(file)]);
        HashSet<string> before = FsTestHelpers.Snapshot(sandbox);

        var executor = new DeleteItemsExecutor(FsTestHelpers.Log);
        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        FsTestHelpers.AssertRemovedOnlyInside(sandbox, before);
        Assert.False(File.Exists(file));
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
        Assert.Single(result.DoneItems);
    }

    [Fact]
    public async Task DeleteItems_SkipsChangedSinceScan()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");
        string file = sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\changed.bin", 20);
        RuleDefinition rule = PerItemRule();
        UserProfileInfo profile = FsTestHelpers.SandboxProfile(sandbox);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);
        ApprovedItem stale = new(FindingItemKind.File, file, 999, 999, 0, null); // the scan saw a different size and time
        CleanupAction action = FsTestHelpers.UserAction(rule, profile, [stale]);

        var executor = new DeleteItemsExecutor(FsTestHelpers.Log);
        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        Assert.True(File.Exists(file));
        Assert.Equal(1, result.SkipCounts[SkipReason.ChangedSinceScan]);
        Assert.Equal(ActionOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task DeleteItems_WholeFolderRemovesFolder()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string temp = sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp");
        string bundle = sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\Temp\\bundle");
        sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\bundle\\a.bin", 10);
        sandbox.CreateFile("Users\\dana\\AppData\\Local\\Temp\\bundle\\nested\\b.bin", 10);
        RuleDefinition rule = PerItemRule();
        UserProfileInfo profile = FsTestHelpers.SandboxProfile(sandbox);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);
        var item = new ApprovedItem(FindingItemKind.WholeFolder, bundle, 0, 0, 0, null);
        CleanupAction action = FsTestHelpers.UserAction(rule, profile, [item]);
        HashSet<string> before = FsTestHelpers.Snapshot(sandbox);

        var executor = new DeleteItemsExecutor(FsTestHelpers.Log);
        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        FsTestHelpers.AssertRemovedOnlyInside(sandbox, before);
        Assert.False(Directory.Exists(bundle));
        Assert.True(Directory.Exists(temp));
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
    }

    /// <summary>user.dev-caches makes one FolderContents item per target root, and the item path IS the root
    /// (for example ...\AppData\Local\npm-cache). It must be cleaned, and the root folder itself must survive.</summary>
    [Fact]
    public async Task DeleteItems_FolderContentsAtRuleRootKeepsRoot()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string cache = sandbox.CreateDirectory("Users\\dana\\AppData\\Local\\npm-cache");
        string outside = sandbox.CreateFile("Users\\dana\\AppData\\Local\\keep.bin", 10);
        sandbox.CreateFile("Users\\dana\\AppData\\Local\\npm-cache\\a.bin", 10);
        sandbox.CreateFile("Users\\dana\\AppData\\Local\\npm-cache\\_cacache\\b.bin", 10);
        RuleDefinition rule = FsTestHelpers.UserRule("user.test-cache", ActionType.DeleteItems,
            new TargetDefinition { Path = "{LocalAppData}\\npm-cache", Include = ["*"], MinAgeDays = 0 });
        UserProfileInfo profile = FsTestHelpers.SandboxProfile(sandbox);
        CleanupExecutionContext context = FsTestHelpers.CreateContext(sandbox, profile);
        var item = new ApprovedItem(FindingItemKind.FolderContents, cache, 20, 20, 0, null);
        CleanupAction action = FsTestHelpers.UserAction(rule, profile, [item]);
        HashSet<string> before = FsTestHelpers.Snapshot(sandbox);

        var executor = new DeleteItemsExecutor(FsTestHelpers.Log);
        ActionResult result = await executor.ExecuteAsync(action, rule, context, NoProgress, CancellationToken.None);

        FsTestHelpers.AssertRemovedOnlyInside(sandbox, before);
        Assert.True(Directory.Exists(cache));
        Assert.Empty(Directory.EnumerateFileSystemEntries(cache));
        Assert.True(File.Exists(outside));
        Assert.Equal(ActionOutcome.Succeeded, result.Outcome);
        Assert.Single(result.DoneItems);
    }
}
