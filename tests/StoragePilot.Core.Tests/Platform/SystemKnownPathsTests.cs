using Serilog.Core;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;
using Xunit;

namespace StoragePilot.Core.Tests.Platform;

public sealed class SystemKnownPathsTests
{
    [Fact]
    public void SystemKnownPaths_UsersRootIsReadableAndNotTheSystemDrive()
    {
        var paths = new SystemKnownPaths(Logger.None);

        Assert.False(string.IsNullOrWhiteSpace(paths.UsersRoot));
        Assert.False(PathUtil.PathEquals(paths.UsersRoot, paths.SystemDrive));
    }

    [Fact]
    public void SystemKnownPaths_GetUserFolders_BuildsPathsFromProfilePathWithoutShellLookup()
    {
        var paths = new SystemKnownPaths(Logger.None);
        var profile = new UserProfileInfo("S-1-5-21-1-2-3-1001", "user", @"C:\Users\user",
            IsInteractiveUser: false, IsProcessUser: false);

        UserFolders folders = paths.GetUserFolders(profile);

        Assert.Equal(@"C:\Users\user", folders.UserProfile);
        Assert.Equal(Path.Join(@"C:\Users\user", "AppData", "Local"), folders.LocalAppData);
        Assert.Equal(Path.Join(@"C:\Users\user", "AppData", "Roaming"), folders.RoamingAppData);
        Assert.Equal(Path.Join(@"C:\Users\user", "AppData", "Local", "Temp"), folders.Temp);
        Assert.Equal(Path.Join(@"C:\Users\user", "Downloads"), folders.Downloads);
    }
}
