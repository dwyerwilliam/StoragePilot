using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

/// <summary>Recycle Bin tests. Every instance uses dryRun: true, so nothing reaches the developer's real Recycle Bin (15.3).</summary>
public sealed class RecycleBinTests
{
    [Fact]
    public void MoveToRecycleBin_DryRunLeavesFileInPlace()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string file = sandbox.CreateFile("Temp\\a.tmp", 10);
        PathSafetyGuard guard = FsTestHelpers.CreateGuard(sandbox);
        SafetyVerdict verdict = guard.CheckDelete(file, [root], DeleteIntent.FileUnderRoot);
        var bin = new RecycleBin(dryRun: true, FsTestHelpers.Log);

        sandbox.AssertInside(file);
        DeleteOutcome outcome = bin.MoveToRecycleBin(file, verdict, IntPtr.Zero);

        Assert.True(outcome.Deleted);
        Assert.Equal("dry run", outcome.Detail);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void MoveToRecycleBin_DeniedVerdictIsNeverExecuted()
    {
        var bin = new RecycleBin(dryRun: true, FsTestHelpers.Log);

        DeleteOutcome outcome = bin.MoveToRecycleBin("C:\\Windows\\System32\\kernel32.dll", SafetyVerdict.Deny("Protected system location"), IntPtr.Zero);

        Assert.False(outcome.Deleted);
        Assert.Equal(SkipReason.Protected, outcome.Reason);
    }

    [Fact]
    public void Empty_DryRunReportsSuccessWithoutCallingTheShell()
    {
        var bin = new RecycleBin(dryRun: true, FsTestHelpers.Log);
        Assert.True(bin.Empty(PathUtil.SystemDriveRoot, IntPtr.Zero));
    }

    [Fact]
    public void Query_ReadsRecycleBinWithoutChangingIt()
    {
        var bin = new RecycleBin(dryRun: true, FsTestHelpers.Log);
        (long bytes, long items) = bin.Query(PathUtil.SystemDriveRoot);
        Assert.True(bytes >= 0);
        Assert.True(items >= 0);
    }

    /// <summary>Controlled folder access can return 0x78 after the folder is already in the Recycle Bin (seen on a real PC).
    /// An item that is gone counts as moved.</summary>
    [Fact]
    public void InterpretShellResult_ErrorButItemGoneCountsAsMoved()
    {
        DeleteOutcome outcome = RecycleBin.InterpretShellResult(0x78, anyAborted: false, sourceStillExists: false);
        Assert.True(outcome.Deleted);
        Assert.Null(outcome.Reason);
    }

    [Fact]
    public void InterpretShellResult_SecurityBlockExplainsControlledFolderAccess()
    {
        DeleteOutcome outcome = RecycleBin.InterpretShellResult(0x78, anyAborted: false, sourceStillExists: true);
        Assert.False(outcome.Deleted);
        Assert.Equal(SkipReason.AccessDenied, outcome.Reason);
        Assert.Equal(RecycleBin.SecurityBlockedMessage, outcome.Detail);
    }

    [Fact]
    public void InterpretShellResult_DeclinedAndSuccessCases()
    {
        Assert.Equal(SkipReason.CancelledByUser, RecycleBin.InterpretShellResult(0, anyAborted: true, sourceStillExists: true).Reason);
        Assert.True(RecycleBin.InterpretShellResult(0, anyAborted: false, sourceStillExists: false).Deleted);
        DeleteOutcome other = RecycleBin.InterpretShellResult(0x7C, anyAborted: false, sourceStillExists: true);
        Assert.False(other.Deleted);
        Assert.Equal(SkipReason.Other, other.Reason);
    }
}
