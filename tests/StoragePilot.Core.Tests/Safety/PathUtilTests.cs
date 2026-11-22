using StoragePilot.Core.Safety;
using Xunit;

namespace StoragePilot.Core.Tests.Safety;

public sealed class PathUtilTests
{
    [Fact]
    public void PathUtil_IsSameOrUnder_RejectsPrefixTrick()
    {
        Assert.False(PathUtil.IsSameOrUnder(@"C:\WindowsApps", @"C:\Windows"));
        Assert.False(PathUtil.IsSameOrUnder(@"C:\Windows2\x", @"C:\Windows"));
    }

    [Fact]
    public void PathUtil_IsSameOrUnder_AcceptsRootAndChildren()
    {
        Assert.True(PathUtil.IsSameOrUnder(@"C:\Windows", @"C:\Windows"));
        Assert.True(PathUtil.IsSameOrUnder(@"C:\Windows\System32", @"C:\Windows"));
        Assert.True(PathUtil.IsSameOrUnder(@"C:\x", @"C:\"));
        Assert.True(PathUtil.IsSameOrUnder(@"C:\", @"C:\"));
    }

    [Fact]
    public void PathUtil_IsSameOrUnder_IsCaseInsensitive()
    {
        Assert.True(PathUtil.IsSameOrUnder(@"c:\WINDOWS\system32", @"C:\Windows"));
    }

    [Fact]
    public void PathUtil_IsSameOrUnder_RejectsOtherDriveAndShorterPath()
    {
        Assert.False(PathUtil.IsSameOrUnder(@"D:\Windows", @"C:\Windows"));
        Assert.False(PathUtil.IsSameOrUnder(@"C:\Win", @"C:\Windows"));
    }

    [Fact]
    public void PathUtil_IsStrictlyUnder_ExcludesRootItself()
    {
        Assert.False(PathUtil.IsStrictlyUnder(@"C:\Windows", @"C:\Windows"));
        Assert.True(PathUtil.IsStrictlyUnder(@"C:\Windows\x", @"C:\Windows"));
    }

    [Fact]
    public void PathUtil_Normalize_RemovesTrailingBackslash()
    {
        Assert.Equal(@"C:\Foo\Bar", PathUtil.Normalize(@"C:\Foo\Bar\"));
    }

    [Fact]
    public void PathUtil_Normalize_KeepsDriveRoot()
    {
        Assert.Equal(@"C:\", PathUtil.Normalize(@"C:\"));
    }

    [Fact]
    public void PathUtil_Normalize_ResolvesDotSegments()
    {
        Assert.Equal(@"C:\b", PathUtil.Normalize(@"C:\a\..\b"));
    }

    [Fact]
    public void PathUtil_Normalize_RejectsEmptyPath()
    {
        Assert.Throws<ArgumentException>(() => PathUtil.Normalize(string.Empty));
    }

    [Fact]
    public void PathUtil_ContainsShortNameSegment_DetectsTildeNames()
    {
        Assert.True(PathUtil.ContainsShortNameSegment(@"C:\PROGRA~1\app.exe"));
        Assert.True(PathUtil.ContainsShortNameSegment(@"C:\Users\XYLEM~1"));
    }

    [Fact]
    public void PathUtil_ContainsShortNameSegment_IgnoresLongNames()
    {
        Assert.False(PathUtil.ContainsShortNameSegment(@"C:\Program Files\app.exe"));
        Assert.False(PathUtil.ContainsShortNameSegment(@"C:\a~b\c"));
    }

    [Fact]
    public void PathUtil_ToLongPathForm_AddsPrefixOnlyOnce()
    {
        Assert.Equal(@"\\?\C:\x", PathUtil.ToLongPathForm(@"C:\x"));
        Assert.Equal(@"\\?\C:\x", PathUtil.ToLongPathForm(@"\\?\C:\x"));
    }
}
