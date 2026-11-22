using Serilog.Core;
using StoragePilot.Core.Platform;
using Xunit;

namespace StoragePilot.Core.Tests.Platform;

public sealed class OneDriveLocatorTests
{
    [Fact]
    public void OneDriveLocator_NullTargetReturnsEmpty()
    {
        var locator = new OneDriveLocator(Logger.None);

        Assert.Empty(locator.GetAccounts(null));
    }
}
