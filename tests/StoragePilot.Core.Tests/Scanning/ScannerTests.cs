using System.Diagnostics;
using Serilog.Core;
using StoragePilot.Core.Model;
using StoragePilot.Core.Scanning;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

public sealed class ScannerTests
{
    private static ScanOptions OptionsFor(TestSandbox sandbox) => new()
    {
        RootPath = sandbox.Root,
        IsElevated = false,
        KnownPaths = new SandboxKnownPaths(sandbox),
        WorkerCount = 2,
    };

    /// <summary>Iterative walk, no recursion (G-19). Returns every file record in the tree.</summary>
    private static List<FileRecord> AllFiles(DirectoryNode root)
    {
        var result = new List<FileRecord>();
        var stack = new Stack<DirectoryNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            DirectoryNode dir = stack.Pop();
            result.AddRange(dir.Files);
            foreach (DirectoryNode child in dir.Children)
            {
                stack.Push(child);
            }
        }

        return result;
    }

    [Fact]
    public async Task Scanner_TotalsEqualSumOfFiles()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile("a.bin", 1000);
        sandbox.CreateFile(@"d1\b.bin", 70000);
        sandbox.CreateFile(@"d1\d2\c.bin", 0);
        var scanner = new Scanner(Logger.None);

        ScanResult result = await scanner.ScanAsync(OptionsFor(sandbox), null, CancellationToken.None);

        List<FileRecord> files = AllFiles(result.Root);
        Assert.Equal(3, files.Count);
        Assert.Equal(files.Sum(f => f.Allocated), result.Root.TotalAllocated);
        Assert.Equal(files.Sum(f => f.Logical), result.Root.TotalLogical);
        Assert.Equal(3, result.Root.FileCount);
        Assert.Equal(2, result.Root.DirCount);
        Assert.Equal(3, result.FilesScanned);
        Assert.Equal(3, result.DirectoriesScanned);
    }

    [Fact]
    public async Task Scanner_CountsHardLinksOnce()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile(@"one\orig.bin", 100000);
        sandbox.CreateDirectory("two");
        sandbox.CreateDirectory("three");
        sandbox.CreateHardLink(@"two\link.bin", sandbox.PathOf(@"one\orig.bin"));
        sandbox.CreateHardLink(@"three\link2.bin", sandbox.PathOf(@"one\orig.bin"));
        var scanner = new Scanner(Logger.None);

        ScanResult result = await scanner.ScanAsync(OptionsFor(sandbox), null, CancellationToken.None);

        Assert.True(result.HardLinksResolved, "The sandbox must be on NTFS for this test.");
        List<FileRecord> links = AllFiles(result.Root);
        Assert.Equal(links.Max(f => f.Allocated), result.Root.TotalAllocated);
        Assert.Equal(links.Max(f => f.Logical), result.Root.TotalLogical);
        ExtensionStat bin = Assert.Single(result.ExtensionStats);
        Assert.Equal(1, bin.FileCount);
    }

    [Fact]
    public async Task Scanner_CancelsWithinTwoSeconds()
    {
        using var sandbox = new TestSandbox();
        for (int i = 0; i < 50; i++)
        {
            sandbox.CreateFile($"dir{i}\\file.bin", 10);
        }

        var scanner = new Scanner(Logger.None);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();   // cancel before the first directory is listed
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scanner.ScanAsync(OptionsFor(sandbox), null, cancellation.Token));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Cancel took {stopwatch.Elapsed}.");
    }
}
