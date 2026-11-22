using StoragePilot.Core.Native;
using StoragePilot.Core.Rules;
using Xunit;

namespace StoragePilot.Core.Tests.Rules;

public sealed class FileFilterTests
{
    private static readonly DateTime Now = new(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
    private const string Root = @"C:\Users\dana\AppData\Local\Temp";

    private static long FileTime(DateTime utc) => utc.ToFileTimeUtc();

    private static TargetDefinition Target(int minAgeDays = 0, long minFileBytes = 0, string[]? include = null,
                                           string[]? exclude = null) =>
        new()
        {
            Path = Root,
            MinAgeDays = minAgeDays,
            MinFileBytes = minFileBytes,
            Include = include ?? ["*"],
            Exclude = exclude ?? [],
        };

    private static FileFilter Filter(TargetDefinition target, IReadOnlyList<string>? excludeFolders = null,
                                     IReadOnlyList<string>? userExclusions = null) =>
        new(target, excludeFolders ?? [], userExclusions ?? [], Now);

    [Fact]
    public void FileFilter_AgeUsesNewerTimestamp()
    {
        FileFilter filter = Filter(Target(minAgeDays: 2));
        string path = Path.Join(Root, "setup.tmp");

        // Created long ago, but written yesterday: the newer timestamp is too recent.
        bool recentWrite = filter.Matches(path, "setup.tmp", 4096,
            FileTime(Now.AddDays(-30)), FileTime(Now.AddDays(-1)), 0);

        // Both timestamps are older than two days.
        bool oldFile = filter.Matches(path, "setup.tmp", 4096,
            FileTime(Now.AddDays(-30)), FileTime(Now.AddDays(-5)), 0);

        Assert.False(recentWrite);
        Assert.True(oldFile);
    }

    [Fact]
    public void FileFilter_AgeUnknownTimesMatchOnlyWithoutMinimumAge()
    {
        string path = Path.Join(Root, "a.tmp");

        Assert.True(Filter(Target(minAgeDays: 0)).Matches(path, "a.tmp", 4096, 0, 0, 0));
        Assert.False(Filter(Target(minAgeDays: 1)).Matches(path, "a.tmp", 4096, 0, 0, 0));
    }

    [Fact]
    public void FileFilter_SkipsReparseAndOnlineOnly()
    {
        FileFilter filter = Filter(Target());
        string path = Path.Join(Root, "file.dat");
        long old = FileTime(Now.AddDays(-30));

        Assert.True(filter.Matches(path, "file.dat", 4096, old, old, 0));
        Assert.False(filter.Matches(path, "file.dat", 4096, old, old, Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT));
        Assert.False(filter.Matches(path, "file.dat", 4096, old, old, 0x1000));    // FILE_ATTRIBUTE_OFFLINE
        Assert.False(filter.Matches(path, "file.dat", 4096, old, old, 0x400000));  // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
    }

    [Fact]
    public void FileFilter_HonorsExcludeFolders()
    {
        string excluded = @"C:\Users\dana\AppData";
        FileFilter filter = Filter(Target(), excludeFolders: [excluded], userExclusions: [@"C:\Users\dana\Keep"]);
        long old = FileTime(Now.AddDays(-30));

        // Inside the excluded folder: rejected.
        Assert.False(filter.Matches(@"C:\Users\dana\AppData\Local\x.tmp", "x.tmp", 4096, old, old, 0));
        // A user exclusion: rejected.
        Assert.False(filter.Matches(@"C:\Users\dana\Keep\y.tmp", "y.tmp", 4096, old, old, 0));
        // A sibling whose name only starts with the excluded name: accepted (prefix-safe check).
        Assert.True(filter.Matches(@"C:\Users\dana\AppDataBackup\z.tmp", "z.tmp", 4096, old, old, 0));
    }

    [Fact]
    public void FileFilter_AppliesIncludeExcludeAndMinimumSize()
    {
        string path = Path.Join(Root, "crash.dmp");
        long old = FileTime(Now.AddDays(-30));
        FileFilter filter = Filter(Target(minFileBytes: 1024, include: ["*.dmp"], exclude: ["keep*"]));

        Assert.True(filter.Matches(path, "crash.dmp", 4096, old, old, 0));
        Assert.False(filter.Matches(path, "crash.txt", 4096, old, old, 0));
        Assert.False(filter.Matches(path, "keep-me.dmp", 4096, old, old, 0));
        Assert.False(filter.Matches(path, "crash.dmp", 512, old, old, 0));
    }
}
