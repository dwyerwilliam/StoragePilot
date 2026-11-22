using StoragePilot.Core.Native;
using Xunit;

namespace StoragePilot.Core.Tests.Native;

public sealed class PrivilegeHelperTests
{
    [Fact]
    public void PrivilegeHelper_ReturnsFalseWhenNotElevated()
    {
        bool result = PrivilegeHelper.TryEnableBackupPrivilege(Serilog.Core.Logger.None);

        if (System.Environment.IsPrivilegedProcess)
        {
            // Running elevated: the call must simply not throw.
            return;
        }

        Assert.False(result);
    }
}
