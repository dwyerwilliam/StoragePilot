using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class SafeTreeWalkerTests
{
    [Fact]
    public void SafeTreeWalker_NeverEntersJunction()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Root");
        sandbox.CreateFile("Root\\top.tmp", 1);
        sandbox.CreateDirectory("Root\\sub");
        sandbox.CreateFile("Root\\sub\\deep.tmp", 1);
        string precious = sandbox.CreateDirectory("Precious");
        sandbox.CreateFile("Precious\\keep.txt", 1);
        sandbox.CreateJunction("Root\\link", precious);

        List<WalkedFile> files = SafeTreeWalker.EnumerateFiles(root, recurse: true, allowCloudFolders: false, CancellationToken.None).ToList();
        List<string> directories = SafeTreeWalker.EnumerateDirectoriesDeepestFirst(root, CancellationToken.None).ToList();

        Assert.Contains(files, file => file.Name == "top.tmp");
        Assert.Contains(files, file => file.Name == "deep.tmp");
        Assert.DoesNotContain(files, file => file.Name == "keep.txt");
        string only = Assert.Single(directories);
        Assert.Equal(PathUtil.Normalize(sandbox.PathOf("Root\\sub")), only);
    }

    [Fact]
    public void SafeTreeWalker_ListsDirectoriesDeepestFirst()
    {
        using var sandbox = new TestSandbox();
        if (!FsTestHelpers.IsOnSystemDrive(sandbox)) return;

        string root = sandbox.CreateDirectory("Root");
        sandbox.CreateDirectory("Root\\a\\b\\c");

        List<string> directories = SafeTreeWalker.EnumerateDirectoriesDeepestFirst(root, CancellationToken.None).ToList();

        int c = directories.FindIndex(path => path.EndsWith("\\c", StringComparison.Ordinal));
        int b = directories.FindIndex(path => path.EndsWith("\\b", StringComparison.Ordinal));
        int a = directories.FindIndex(path => path.EndsWith("\\a", StringComparison.Ordinal));
        Assert.True(c >= 0 && b >= 0 && a >= 0, string.Join(", ", directories));
        Assert.True(c < b && b < a, string.Join(", ", directories));
        Assert.DoesNotContain(directories, path => PathUtil.PathEquals(path, PathUtil.Normalize(root)));
    }
}
