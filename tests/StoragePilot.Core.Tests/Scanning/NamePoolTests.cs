using Serilog.Core;
using StoragePilot.Core.Model;
using StoragePilot.Core.Scanning;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

public sealed class NamePoolTests
{
    private static ScanOptions OptionsFor(TestSandbox sandbox) => new()
    {
        RootPath = sandbox.Root,
        IsElevated = false,
        KnownPaths = new SandboxKnownPaths(sandbox),
        WorkerCount = 2,
    };

    [Fact]
    public void NamePool_EqualNamesShareOneInstance()
    {
        var pool = new NamePool();
        char[] first = "LICENSE".ToCharArray();
        char[] second = "LICENSE".ToCharArray();

        string a = pool.Get(first);
        string b = pool.Get(second);

        Assert.Same(a, b);
        Assert.Equal("LICENSE", a);
    }

    [Fact]
    public void NamePool_IsOrdinal()
    {
        var pool = new NamePool();

        string upper = pool.Get("Setup.exe");
        string lower = pool.Get("setup.exe");

        Assert.NotSame(upper, lower);
        Assert.Equal("Setup.exe", upper);
        Assert.Equal("setup.exe", lower);
    }

    [Fact]
    public void NamePool_ParallelGetsShareOneInstance()
    {
        var pool = new NamePool();
        var results = new string[10_000];

        Parallel.For(0, results.Length, i =>
        {
            char[] chars = "index.js".ToCharArray();   // a new buffer each time, like the enumerator
            results[i] = pool.Get(chars);
        });

        string first = results[0];
        Assert.Equal("index.js", first);
        foreach (string result in results)
        {
            Assert.Same(first, result);
        }
    }

    [Fact]
    public async Task Scanner_SharesEqualFileNames()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile(@"a\LICENSE", 10);
        sandbox.CreateFile(@"b\LICENSE", 20);
        var scanner = new Scanner(Logger.None);

        ScanResult result = await scanner.ScanAsync(OptionsFor(sandbox), null, CancellationToken.None);

        DirectoryNode a = Assert.Single(result.Root.Children, c => c.Name == "a");
        DirectoryNode b = Assert.Single(result.Root.Children, c => c.Name == "b");
        FileRecord fileA = Assert.Single(a.Files);
        FileRecord fileB = Assert.Single(b.Files);
        Assert.Same(fileA.Name, fileB.Name);
    }
}
