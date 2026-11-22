using Serilog.Core;
using StoragePilot.Core.Model;
using StoragePilot.Core.Scanning;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

public sealed class ScannerEnumerationTests
{
    private static ScanOptions OptionsFor(TestSandbox sandbox) => new()
    {
        RootPath = sandbox.Root,
        IsElevated = false,
        KnownPaths = new SandboxKnownPaths(sandbox),
        WorkerCount = 2,
    };

    [Fact]
    public async Task Scanner_DoesNotFollowJunctionLoop()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile(@"a\file.bin", 10);
        sandbox.CreateJunction("loop", sandbox.Root);   // junction back to the scan root
        var scanner = new Scanner(Logger.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)); // a regression must fail, not hang

        Scanner.EnumerationOutput output = await scanner.EnumerateAsync(OptionsFor(sandbox), null, timeout.Token);

        DirectoryNode loop = Assert.Single(output.Root.Children, c => c.Name == "loop");
        Assert.True((loop.Flags & NodeFlags.ReparsePointNotFollowed) != 0);
        Assert.Empty(loop.Children);
        Assert.Empty(loop.Files);
        Assert.Equal(2, output.Counters.Directories); // the root and "a" only
    }

    [Fact]
    public async Task Scanner_EnumeratesFilesAndDirectoriesIntoTree()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile("top.bin", 1000);
        sandbox.CreateFile(@"sub\deep\inner.bin", 70000);
        var scanner = new Scanner(Logger.None);

        Scanner.EnumerationOutput output = await scanner.EnumerateAsync(OptionsFor(sandbox), null, CancellationToken.None);

        Assert.Equal(2, output.Counters.Files);
        Assert.Equal(3, output.Counters.Directories);
        DirectoryNode sub = Assert.Single(output.Root.Children);
        DirectoryNode deep = Assert.Single(sub.Children);
        Assert.Equal(sandbox.PathOf(@"sub\deep"), deep.GetFullPath());
        Assert.Equal("inner.bin", Assert.Single(deep.Files).Name);
    }
}
