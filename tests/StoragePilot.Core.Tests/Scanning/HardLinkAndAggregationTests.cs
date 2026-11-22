using StoragePilot.Core.Model;
using StoragePilot.Core.Native;
using StoragePilot.Core.Scanning;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

/// <summary>In-memory tree tests: no file system access.</summary>
public sealed class HardLinkAndAggregationTests
{
    private static DirectoryNode Dir(string name, DirectoryNode? parent) =>
        new(name, parent, Win32Constants.FILE_ATTRIBUTE_DIRECTORY, 0, 0, 0);

    private static FileRecord File(string name, long fileId, long allocated) => new()
    {
        Name = name,
        FileId = fileId,
        Logical = allocated,
        Allocated = allocated,
        Category = Category.Other,
    };

    [Fact]
    public void HardLinkResolver_FirstInNameOrderWins()
    {
        // Two links to file id 42 in sibling folders. "a" sorts first, so "a" keeps the count.
        DirectoryNode root = Dir("C:\\", null);
        DirectoryNode b = Dir("b", root);
        DirectoryNode a = Dir("a", root);
        root.Children.Add(b);
        root.Children.Add(a);
        b.Files = [File("x.bin", 42, 100)];
        a.Files = [File("y.bin", 42, 100)];

        TreeSorter.SortByName(root);
        HardLinkResolver.Resolve(root, fileCountHint: 2);

        Assert.Equal(FileFlags.None, a.Files[0].Flags & FileFlags.HardLinkDuplicate);
        Assert.Equal(FileFlags.HardLinkDuplicate, b.Files[0].Flags & FileFlags.HardLinkDuplicate);
    }

    [Fact]
    public void Aggregator_ComputesTotalsAndCounts()
    {
        DirectoryNode root = Dir("C:\\", null);
        DirectoryNode child = Dir("child", root);
        DirectoryNode grandchild = Dir("grand", child);
        root.Children.Add(child);
        child.Children.Add(grandchild);
        root.Files = [File("root.bin", 1, 10)];
        child.Files = [File("child.bin", 2, 20), File("child2.bin", 3, 30)];
        grandchild.Files = [File("grand.bin", 4, 40)];

        Aggregator.Aggregate(root);

        Assert.Equal(10, root.OwnAllocated);
        Assert.Equal(100, root.TotalAllocated);
        Assert.Equal(100, root.TotalLogical);
        Assert.Equal(4, root.FileCount);
        Assert.Equal(2, root.DirCount);
        Assert.Equal(90, child.TotalAllocated);
        Assert.Equal(40, grandchild.TotalAllocated);
        Assert.Equal(1, child.DirCount);
        Assert.Equal(0, grandchild.DirCount);
    }

    [Fact]
    public void ExtensionStatsBuilder_SkipsHardLinkDuplicatesAndSortsByBytes()
    {
        var extensions = new ExtensionTable();
        ushort dll = extensions.GetOrAddForFileName("a.dll");
        ushort txt = extensions.GetOrAddForFileName("b.txt");
        DirectoryNode root = Dir("C:\\", null);
        FileRecord dllFile = File("a.dll", 1, 500);
        dllFile.ExtensionId = dll;
        FileRecord txtFile = File("b.txt", 2, 100);
        txtFile.ExtensionId = txt;
        FileRecord duplicate = File("c.txt", 3, 900);
        duplicate.ExtensionId = txt;
        duplicate.Flags = FileFlags.HardLinkDuplicate;
        root.Files = [dllFile, txtFile, duplicate];

        IReadOnlyList<ExtensionStat> stats = ExtensionStatsBuilder.Build(root, extensions);

        Assert.Equal(2, stats.Count);
        Assert.Equal(".dll", stats[0].Extension);
        Assert.Equal(500, stats[0].Bytes);
        Assert.Equal(".txt", stats[1].Extension);
        Assert.Equal(100, stats[1].Bytes);
        Assert.Equal(1, stats[1].FileCount);
    }
}
