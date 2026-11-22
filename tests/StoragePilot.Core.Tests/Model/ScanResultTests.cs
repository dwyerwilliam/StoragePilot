using StoragePilot.Core.Model;
using Xunit;

namespace StoragePilot.Core.Tests.Model;

public sealed class ScanResultTests
{
    /// <summary>
    /// Builds this tree under rootName:
    ///   Windows (file a.bin: 100 allocated, 80 logical)
    ///     Temp  (files b.bin: 50/40, c.bin: 30/20)
    /// Totals are set by hand because the Aggregator (Phase 2) does not exist yet.
    /// </summary>
    private static ScanResult BuildResult(string rootName)
    {
        var root = new DirectoryNode(rootName, null, 0, 0, 0, 0);
        var windows = new DirectoryNode("Windows", root, 0, 0, 0, 0);
        var temp = new DirectoryNode("Temp", windows, 0, 0, 0, 0);
        root.Children.Add(windows);
        windows.Children.Add(temp);

        windows.Files = [new FileRecord { Name = "a.bin", Logical = 80, Allocated = 100 }];
        temp.Files =
        [
            new FileRecord { Name = "b.bin", Logical = 40, Allocated = 50 },
            new FileRecord { Name = "c.bin", Logical = 20, Allocated = 30 },
        ];

        temp.OwnAllocated = 80;
        temp.TotalAllocated = 80;
        temp.TotalLogical = 60;
        temp.FileCount = 2;

        windows.OwnAllocated = 100;
        windows.TotalAllocated = 180;
        windows.TotalLogical = 140;
        windows.FileCount = 3;
        windows.DirCount = 1;

        root.TotalAllocated = 180;
        root.TotalLogical = 140;
        root.FileCount = 3;
        root.DirCount = 2;

        return new ScanResult
        {
            Root = root,
            Volume = new VolumeInfo(rootName, "NTFS", string.Empty, 1000, 100),
            Extensions = new ExtensionTable(),
            ExtensionStats = Array.Empty<ExtensionStat>(),
            StartedUtc = DateTime.UtcNow,
            Duration = TimeSpan.Zero,
            WasElevated = false,
            HardLinksResolved = false,
            FilesScanned = 3,
            DirectoriesScanned = 2,
            AccessDeniedCount = 0,
            ErrorCount = 0,
            AccessDeniedPaths = Array.Empty<string>(),
        };
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\SPTests\abc")]
    public void DirectoryNode_GetFullPath_WorksForBothRootKinds(string rootName)
    {
        ScanResult result = BuildResult(rootName);
        DirectoryNode temp = result.Root.FindChild("Windows")!.FindChild("Temp")!;

        Assert.Equal(Path.Join(rootName, "Windows", "Temp"), temp.GetFullPath());
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\SPTests\abc")]
    public void ScanResult_FindDirectory_WorksForBothRootKinds(string rootName)
    {
        ScanResult result = BuildResult(rootName);

        Assert.Same(result.Root, result.FindDirectory(rootName));
        Assert.Same(result.Root.FindChild("Windows")!.FindChild("Temp"),
            result.FindDirectory(Path.Join(rootName, "Windows", "Temp")));
        Assert.Null(result.FindDirectory(Path.Join(rootName, "Missing")));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\SPTests\abc")]
    public void ScanResult_FindDirectory_RejectsPrefixTrick(string rootName)
    {
        ScanResult result = BuildResult(rootName);

        Assert.Null(result.FindDirectory(rootName.TrimEnd('\\') + "xyz\\Windows"));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\SPTests\abc")]
    public void ScanResult_FindNode_FindsFile(string rootName)
    {
        ScanResult result = BuildResult(rootName);

        NodeRef? node = result.FindNode(Path.Join(rootName, "Windows", "Temp", "b.bin"));

        Assert.NotNull(node);
        Assert.True(node!.Value.IsFile);
        Assert.Equal("b.bin", node.Value.GetName());
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\SPTests\abc")]
    public void ScanResult_ApplyRemoval_FileSubtractsFromAncestors(string rootName)
    {
        ScanResult result = BuildResult(rootName);
        DirectoryNode temp = result.Root.FindChild("Windows")!.FindChild("Temp")!;
        DirectoryNode windows = result.Root.FindChild("Windows")!;

        result.ApplyRemoval(NodeRef.ForFile(temp, 0)); // b.bin: 50 allocated, 40 logical

        Assert.True((temp.Files[0].Flags & FileFlags.Removed) != 0);
        Assert.Equal(30, temp.TotalAllocated);
        Assert.Equal(30, temp.OwnAllocated);
        Assert.Equal(20, temp.TotalLogical);
        Assert.Equal(1, temp.FileCount);
        Assert.Equal(130, windows.TotalAllocated);
        Assert.Equal(100, windows.TotalLogical);
        Assert.Equal(130, result.Root.TotalAllocated);
        Assert.Equal(2, result.Root.FileCount);
        Assert.True(result.IsStale);
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\SPTests\abc")]
    public void ScanResult_ApplyRemoval_DirectoryRemovesSubtree(string rootName)
    {
        ScanResult result = BuildResult(rootName);
        DirectoryNode windows = result.Root.FindChild("Windows")!;
        DirectoryNode temp = windows.FindChild("Temp")!;

        result.ApplyRemoval(NodeRef.ForDirectory(temp));

        Assert.Null(windows.FindChild("Temp"));
        Assert.True((temp.Flags & NodeFlags.Removed) != 0);
        Assert.Equal(100, windows.TotalAllocated);
        Assert.Equal(1, windows.FileCount);
        Assert.Equal(0, windows.DirCount);
        Assert.Equal(100, result.Root.TotalAllocated);
        Assert.Equal(1, result.Root.DirCount);
        Assert.True(result.IsStale);
    }

    [Fact]
    public void ScanResult_ApplyRemoval_RootCannotBeRemoved()
    {
        ScanResult result = BuildResult(@"C:\");

        Assert.Throws<InvalidOperationException>(() => result.ApplyRemoval(NodeRef.ForDirectory(result.Root)));
    }
}
