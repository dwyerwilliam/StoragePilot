using StoragePilot.Core.Native;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Native;

public sealed class DirectoryEnumeratorTests
{
    private static List<RawEntry> List(string path, out EnumStatus status)
    {
        var buffer = new byte[DirectoryEnumerator.BufferSize];
        var results = new List<RawEntry>();
        status = DirectoryEnumerator.Enumerate(path, buffer, results, out _);
        return results;
    }

    [Fact]
    public void DirectoryEnumerator_ListsFilesWithSizes()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile("empty.bin", 0);
        sandbox.CreateFile("small.bin", 1);
        sandbox.CreateFile("medium.bin", 1000);
        sandbox.CreateFile("large.bin", 70000);

        List<RawEntry> entries = List(sandbox.Root, out EnumStatus status);

        Assert.Equal(EnumStatus.Ok, status);
        Assert.Equal(4, entries.Count);
        foreach (RawEntry entry in entries)
        {
            Assert.Equal(new FileInfo(sandbox.PathOf(entry.Name)).Length, entry.Logical);
            Assert.False(entry.IsDirectory);
        }
    }

    [Fact]
    public void DirectoryEnumerator_AllocatedAtLeastLogicalForLargeFiles()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile("large.bin", 70000);

        List<RawEntry> entries = List(sandbox.Root, out _);

        RawEntry entry = Assert.Single(entries);
        Assert.Equal(70000, entry.Logical);
        Assert.True(entry.Allocated >= entry.Logical, $"Allocated {entry.Allocated} < Logical {entry.Logical}");
    }

    [Fact]
    public void DirectoryEnumerator_HandlesUnicodeNames()
    {
        using var sandbox = new TestSandbox();
        const string name = "Ünïcødé 日本語 🎵.txt";
        sandbox.CreateFile(name, 5);

        List<RawEntry> entries = List(sandbox.Root, out EnumStatus status);

        Assert.Equal(EnumStatus.Ok, status);
        Assert.Equal(name, Assert.Single(entries).Name);
    }

    [Fact]
    public void DirectoryEnumerator_HandlesPathsLongerThan260()
    {
        using var sandbox = new TestSandbox();
        string deep = sandbox.Root;
        for (int i = 0; i < 4; i++)
        {
            deep = Path.Join(deep, new string((char)('a' + i), 60));
        }

        Directory.CreateDirectory(deep);
        Assert.True(deep.Length > 260, $"Test path is only {deep.Length} characters.");
        File.WriteAllBytes(Path.Join(deep, "deep.bin"), new byte[123]);

        List<RawEntry> entries = List(deep, out EnumStatus status);

        Assert.Equal(EnumStatus.Ok, status);
        RawEntry entry = Assert.Single(entries);
        Assert.Equal("deep.bin", entry.Name);
        Assert.Equal(123, entry.Logical);
    }

    [Fact]
    public void DirectoryEnumerator_SpansMultipleBuffers()
    {
        using var sandbox = new TestSandbox();
        for (int i = 0; i < 3000; i++)
        {
            sandbox.CreateFile($"file-{i:D4}.dat", 0);
        }

        List<RawEntry> entries = List(sandbox.Root, out EnumStatus status);

        Assert.Equal(EnumStatus.Ok, status);
        Assert.Equal(3000, entries.Count);
        Assert.Equal(3000, entries.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void DirectoryEnumerator_ReturnsNotFoundForMissingDirectory()
    {
        using var sandbox = new TestSandbox();

        List<RawEntry> entries = List(sandbox.PathOf("missing"), out EnumStatus status);

        Assert.Equal(EnumStatus.NotFound, status);
        Assert.Empty(entries);
    }

    [Fact]
    public void DirectoryEnumerator_ReportsJunctionAsReparsePointWithMountPointTag()
    {
        using var sandbox = new TestSandbox();
        string target = sandbox.CreateDirectory("target");
        sandbox.CreateFile("target\\inside.bin", 10);
        string link = sandbox.CreateJunction("link", target);

        List<RawEntry> entries = List(sandbox.Root, out EnumStatus status);

        Assert.Equal(EnumStatus.Ok, status);
        RawEntry entry = entries.Single(e => e.Name == "link");
        Assert.True(entry.IsReparsePoint);
        Assert.True(entry.IsDirectory);
        Assert.Equal(Win32Constants.IO_REPARSE_TAG_MOUNT_POINT, entry.ReparseTag);
        Assert.Equal(Win32Constants.IO_REPARSE_TAG_MOUNT_POINT, DirectoryEnumerator.ReadReparseTag(link));
    }
}
