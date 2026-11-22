using Serilog.Core;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Rules;

public sealed class TargetExpanderTests
{
    [Fact]
    public void TargetExpander_NeverReturnsJunctionInWildcardPath()
    {
        using var sandbox = new TestSandbox();
        string real = sandbox.CreateFile(Path.Join("Users", "dana", "Cache", "data.bin"), 1024);
        string precious = sandbox.CreateFile(Path.Join("precious", "keep.txt"), 1024);
        sandbox.CreateDirectory(Path.Join("Users", "bob"));
        string link = sandbox.CreateJunction(Path.Join("Users", "bob", "Cache"), Path.GetDirectoryName(precious)!);

        var expander = new TargetExpander(Logger.None);
        string pattern = Path.Join(sandbox.Root, "Users", "*", "Cache");

        IReadOnlyList<string> found = expander.ExpandLive(pattern);

        sandbox.AssertInside(link);
        Assert.Contains(Path.GetDirectoryName(real)!, found, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(link, found, StringComparer.OrdinalIgnoreCase);
        Assert.All(found, path => Assert.DoesNotContain(Path.GetDirectoryName(precious)!, path, StringComparison.OrdinalIgnoreCase));
    }
}
