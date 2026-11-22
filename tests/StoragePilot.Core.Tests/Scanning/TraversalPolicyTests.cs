using StoragePilot.Core.Native;
using StoragePilot.Core.Scanning;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

public sealed class TraversalPolicyTests
{
    private const uint Dir = Win32Constants.FILE_ATTRIBUTE_DIRECTORY;
    private const uint DirReparse = Win32Constants.FILE_ATTRIBUTE_DIRECTORY | Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT;

    [Fact]
    public void TraversalPolicy_Decides()
    {
        // A normal folder is traversed.
        Assert.Equal(TraversalDecision.Traverse, TraversalPolicy.Decide(Dir, 0));

        // A junction (mount point tag) is never entered.
        Assert.Equal(TraversalDecision.DoNotTraverse, TraversalPolicy.Decide(DirReparse, Win32Constants.IO_REPARSE_TAG_MOUNT_POINT));

        // OneDrive cloud folder tag CLOUD_6 is listed (TraverseCloud).
        Assert.Equal(TraversalDecision.TraverseCloud, TraversalPolicy.Decide(DirReparse, 0x9000601A));

        // Symlink tag is never entered.
        Assert.Equal(TraversalDecision.DoNotTraverse, TraversalPolicy.Decide(DirReparse, 0xA0000003));

        // Reparse attribute with tag 0 (unreadable tag) is never entered.
        Assert.Equal(TraversalDecision.DoNotTraverse, TraversalPolicy.Decide(DirReparse, 0));
    }
}
