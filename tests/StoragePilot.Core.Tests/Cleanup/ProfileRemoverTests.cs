using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class ProfileRemoverTests
{
    [Theory]
    [InlineData("")]
    [InlineData("S-1-5-21-1-2-3-1001' OR 1=1 --")]
    [InlineData("s-1-5-21-1-2-3-1001")]
    [InlineData("1001")]
    [InlineData("S-1-5-21-1-2-3-1001\"")]
    public void ProfileRemover_RejectsMalformedSid(string sid)
    {
        // The SID check runs before any WMI object is created, so no profile can be touched.
        var remover = new ProfileRemover(new FakeKnownPaths(), FsTestHelpers.Log);

        Assert.Throws<ArgumentException>(() => remover.Remove(sid));
    }
}
