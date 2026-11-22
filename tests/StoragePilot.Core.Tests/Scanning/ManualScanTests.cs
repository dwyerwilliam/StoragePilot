using System.Security.Principal;
using Serilog.Core;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Scanning;
using Xunit;

namespace StoragePilot.Core.Tests.Scanning;

public sealed class ManualScanTests
{
    /// <summary>
    /// Read-only scan of the real system drive (metadata only, nothing is deleted). Developers un-skip it locally.
    /// Elevated runs should report a total within 10 percent of used space.
    /// </summary>
    [Fact(Skip = "manual")]
    public async Task Manual_ScanSystemDrive_LogsStats()
    {
        var paths = new SystemKnownPaths(Logger.None);
        bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        var options = new ScanOptions
        {
            RootPath = PathUtil.SystemDriveRoot,
            IsElevated = elevated,
            KnownPaths = paths,
        };

        var scanner = new Scanner(Logger.None);
        ScanResult result = await scanner.ScanAsync(options, null, CancellationToken.None);

        Console.WriteLine($"Files: {result.FilesScanned}, directories: {result.DirectoriesScanned}, " +
                          $"access denied: {result.AccessDeniedCount}, errors: {result.ErrorCount}");
        Console.WriteLine($"Total allocated: {result.Root.TotalAllocated} bytes, used on volume: {result.Volume.UsedBytes} bytes, " +
                          $"unaccounted: {result.UnaccountedBytes} bytes, duration: {result.Duration}");
    }
}
