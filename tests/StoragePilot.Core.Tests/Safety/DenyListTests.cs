using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Safety;

public sealed class DenyListTests
{
    private static DenyList CreateDenyList() =>
        new(new FakeKnownPaths(), [@"C:\Users\dana"], []);

    [Fact]
    public void DenyList_NoExceptionInsideAbsoluteDeny()
    {
        IReadOnlyList<string> violations = CreateDenyList().ExceptionsInsideAbsoluteDeny();
        Assert.Empty(violations);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Users\dana\AppData\Local\Microsoft\Office\16.0")]
    [InlineData(@"C:\Users\dana\AppData\Roaming\Microsoft\Protect")]
    public void DenyList_RejectsAbsoluteDenyRoots(string root)
    {
        Assert.False(CreateDenyList().IsRootAllowed(root));
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp")]
    [InlineData(@"C:\Windows\SoftwareDistribution\Download")]
    [InlineData(@"C:\Users\dana\Downloads")]
    public void DenyList_AllowsExpectedRoots(string root)
    {
        Assert.True(CreateDenyList().IsRootAllowed(root));
    }

    [Fact]
    public void DenyList_RejectsWindowsRootWithoutException()
    {
        Assert.False(CreateDenyList().IsRootAllowed(@"C:\Windows\Logs"));
    }

    [Theory]
    [InlineData("pagefile.sys")]
    [InlineData("NTUSER.DAT")]
    [InlineData("UsrClass.dat.LOG1")]
    [InlineData("mail.PST")]
    public void DenyList_MatchesProtectedFileNames(string fileName)
    {
        Assert.True(CreateDenyList().IsProtectedFileName(fileName));
    }

    [Fact]
    public void DenyList_OneDriveRootsOnlyWhenRequested()
    {
        var denyList = new DenyList(new FakeKnownPaths(), [@"C:\Users\dana"], [@"C:\Users\dana\OneDrive"]);
        Assert.True(denyList.IsAbsolutelyDenied(@"C:\Users\dana\OneDrive\a.docx"));
        Assert.False(denyList.IsAbsolutelyDenied(@"C:\Users\dana\OneDrive\a.docx", includeOneDriveRoots: false));
    }
}
