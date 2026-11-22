using System.Security.Principal;
using Serilog.Core;
using StoragePilot.Core.Platform;
using Xunit;

namespace StoragePilot.Core.Tests.Platform;

public sealed class ProfileEnumeratorTests
{
    [Fact]
    public void ProfileEnumerator_NotElevatedReturnsOnlyProcessUser()
    {
        // Read-only: reads the real ProfileList key and nothing is written.
        string processSid;
        using (var identity = WindowsIdentity.GetCurrent())
        {
            processSid = identity.User!.Value;
        }

        var enumerator = new ProfileEnumerator(new SystemKnownPaths(Logger.None), Logger.None);

        IReadOnlyList<UserProfileInfo> profiles = enumerator.GetProfiles(false, processSid, null);

        Assert.All(profiles, p => Assert.True(p.IsProcessUser));
        Assert.All(profiles, p => Assert.Equal(processSid, p.Sid, StringComparer.OrdinalIgnoreCase));
    }
}
