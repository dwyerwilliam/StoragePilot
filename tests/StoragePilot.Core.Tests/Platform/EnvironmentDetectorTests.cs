using Serilog.Core;
using StoragePilot.Core.Platform;
using Xunit;

namespace StoragePilot.Core.Tests.Platform;

public sealed class EnvironmentDetectorTests
{
    /// <summary>Runs against the real machine. It only reads the machine (registry, WMI, services) and never writes.</summary>
    [Fact]
    public async Task EnvironmentDetector_DoesNotThrow()
    {
        var detector = new EnvironmentDetector(new SystemKnownPaths(Logger.None), Logger.None);

        EnvironmentInfo info = await detector.DetectAsync(CancellationToken.None);

        Assert.NotNull(info);
        Assert.True(info.OsBuild > 0, "The OS build should always be detected.");
        Assert.NotNull(info.Management);
        Assert.NotNull(info.Profiles);
        Assert.NotNull(info.OneDriveAccounts);
    }
}
