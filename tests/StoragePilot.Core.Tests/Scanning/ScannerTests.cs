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
        // 40 chains of 100 nested folders = 4,000 nested directories (short paths, no long-path issues).
        using var sandbox = new TestSandbox();
        for (int chain = 0; chain < 40; chain++)
        {
            string relative = $"chain{chain}";
            for (int depth = 0; depth < 100; depth++)
            {
                relative = Path.Join(relative, "d");
            }

            sandbox.CreateFile(Path.Join(relative, "file.bin"), 10);
        }

        var scanner = new Scanner(Logger.None);
        using var cancellation = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        long cancelledAtTicks = -1;

        void Cancel()
        {
            if (Interlocked.CompareExchange(ref cancelledAtTicks, clock.ElapsedTicks, -1) == -1)
            {
                cancellation.Cancel();
            }
        }

        // Cancel after the first progress report, or after 50 ms, whichever comes first.
        var progress = new Progress<ScanProgress>(_ => Cancel());
        _ = Task.Delay(TimeSpan.FromMilliseconds(50)).ContinueWith(_ => Cancel(), TaskScheduler.Default);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scanner.ScanAsync(OptionsFor(sandbox), progress, cancellation.Token));

        long endedTicks = clock.ElapsedTicks;
        Assert.True(cancelledAtTicks >= 0, "The scan finished before any cancel was requested.");
        TimeSpan afterCancel = TimeSpan.FromTicks(endedTicks - cancelledAtTicks);
        Assert.True(afterCancel < TimeSpan.FromSeconds(2), $"The scan took {afterCancel} to stop after cancel.");
    }
}
