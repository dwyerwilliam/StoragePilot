using StoragePilot.Core.Logging;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

public sealed class AppPathsTests
{
    [Fact]
    public void AppPaths_DeleteOwnFileRefusesOutsideWork()
    {
        // The file is inside the sandbox, which is not Work or UserLogs. It must survive the call.
        using var sandbox = new TestSandbox();
        string outside = sandbox.CreateFile("outside.txt", 10);

        Assert.Throws<InvalidOperationException>(() => AppPaths.DeleteOwnFile(outside));

        Assert.True(File.Exists(outside));
        sandbox.AssertInside(outside);
    }
}
