using Serilog.Core;
using StoragePilot.Core.Platform;
using Xunit;

namespace StoragePilot.Core.Tests.Platform;

public sealed class InteractiveUserResolverTests
{
    [Fact]
    public void InteractiveUserResolver_ResolveDoesNotThrow()
    {
        // Read-only: queries the session and the registry. The result depends on the machine, so only the shape is checked.
        InteractiveUser? user = new InteractiveUserResolver(Logger.None).Resolve();

        if (user is not null)
        {
            Assert.False(string.IsNullOrEmpty(user.UserName));
            Assert.False(string.IsNullOrEmpty(user.Sid));
            Assert.False(string.IsNullOrEmpty(user.ProfilePath));
        }
    }
}
