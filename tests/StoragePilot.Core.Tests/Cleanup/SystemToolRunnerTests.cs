using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

/// <summary>Tests the argument checks of SystemToolRunner. Every path used here is refused before a process starts, and none
/// of them exists, so no test can run a tool.</summary>
public sealed class SystemToolRunnerTests
{
    [Fact]
    public async Task SystemToolRunner_RejectsNonSystemExecutable()
    {
        var runner = new SystemToolRunner(FsTestHelpers.Log);
        string systemFolder = Environment.SystemDirectory;

        // A tool outside the system folder.
        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync(@"C:\Users\Public\Downloads\nope-tool.exe", [], TimeSpan.FromSeconds(5), CancellationToken.None));

        // A relative name, which would be resolved through PATH.
        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync("cmd.exe", [], TimeSpan.FromSeconds(5), CancellationToken.None));

        // The system folder itself is not an executable under it.
        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync(systemFolder, [], TimeSpan.FromSeconds(5), CancellationToken.None));

        // A path that climbs out of the system folder with "..".
        string escaping = Path.Join(systemFolder, @"..\Temp\nope-tool.exe");
        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync(escaping, [], TimeSpan.FromSeconds(5), CancellationToken.None));
    }
}
