using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class FileDeleterTests
{
    [Fact]
    public void DeleteFile_DeletesFileInsideRoot()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string file = sandbox.CreateFile("Temp\\a.tmp", 10);
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        sandbox.AssertInside(file);
        DeleteOutcome outcome = deleter.DeleteFile(file, [root], DeleteIntent.FileUnderRoot);

        Assert.True(outcome.Deleted, outcome.Detail);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void DeleteFile_RefusesFileOutsideRoot()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string keep = sandbox.CreateFile("Other\\keep.txt", 10);
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        DeleteOutcome outcome = deleter.DeleteFile(keep, [root], DeleteIntent.FileUnderRoot);

        Assert.False(outcome.Deleted);
        Assert.Equal(SkipReason.Protected, outcome.Reason);
        Assert.True(File.Exists(keep));
    }

    [Fact]
    public void DeleteFile_DryRunDeletesNothing()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string file = sandbox.CreateFile("Temp\\a.tmp", 10);
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox), dryRun: true);

        DeleteOutcome outcome = deleter.DeleteFile(file, [root], DeleteIntent.FileUnderRoot);

        Assert.True(outcome.Deleted);
        Assert.Equal("dry run", outcome.Detail);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void DeleteFile_ClearsReadOnlyBitThenDeletes()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string file = sandbox.CreateFile("Temp\\locked.tmp", 10);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        DeleteOutcome outcome = deleter.DeleteFile(file, [root], DeleteIntent.FileUnderRoot);

        Assert.True(outcome.Deleted, outcome.Detail);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void DeleteFile_LockedFileIsSkippedAsInUse()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string file = sandbox.CreateFile("Temp\\busy.tmp", 10);
        using FileStream held = sandbox.LockFile(file);
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        DeleteOutcome outcome = deleter.DeleteFile(file, [root], DeleteIntent.FileUnderRoot);

        Assert.False(outcome.Deleted);
        Assert.Equal(SkipReason.InUse, outcome.Reason);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void DeleteEmptyDirectory_RemovesEmptyFolder()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string empty = sandbox.CreateDirectory("Temp\\empty");
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        DeleteOutcome outcome = deleter.DeleteEmptyDirectory(empty, [root], DeleteIntent.EmptyDirectoryUnderRoot);

        Assert.True(outcome.Deleted, outcome.Detail);
        Assert.False(Directory.Exists(empty));
        Assert.True(Directory.Exists(root));
    }

    [Fact]
    public void DeleteEmptyDirectory_LeavesNonEmptyFolderAlone()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        string folder = sandbox.CreateDirectory("Temp\\full");
        string file = sandbox.CreateFile("Temp\\full\\a.tmp", 1);
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        DeleteOutcome outcome = deleter.DeleteEmptyDirectory(folder, [root], DeleteIntent.EmptyDirectoryUnderRoot);

        Assert.False(outcome.Deleted);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void DeleteEmptyDirectory_RejectsFileIntent()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Temp");
        FileDeleter deleter = FsTestHelpers.CreateDeleter(FsTestHelpers.CreateGuard(sandbox));

        Assert.Throws<ArgumentException>(() => deleter.DeleteEmptyDirectory(root, [root], DeleteIntent.FileUnderRoot));
    }
}
