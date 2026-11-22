using StoragePilot.Core.Scanning;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

public sealed class ScanProgressTests
{
    [Fact]
    public void ScanProgress_FractionIsCappedBelowOne()
    {
        var overshoot = new ScanProgress(0, 0, AllocatedBytes: 200, 0, "C:\\", TimeSpan.Zero, VolumeUsedBytes: 100);
        var empty = new ScanProgress(0, 0, AllocatedBytes: 0, 0, "C:\\", TimeSpan.Zero, VolumeUsedBytes: 0);

        Assert.Equal(0.99, overshoot.Fraction);
        Assert.Equal(0, empty.Fraction);
    }
}
