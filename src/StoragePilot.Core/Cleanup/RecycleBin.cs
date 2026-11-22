using System.Runtime.InteropServices;
using StoragePilot.Core.Native;

namespace StoragePilot.Core.Cleanup;

/// <summary>Recycle Bin access. Phase 6 provides the constructor and Query only (read-only). MoveToRecycleBin and Empty
/// arrive in Phase 7 with the safety guard. Only the interactive user's UI process may use it (§15.3).</summary>
public sealed class RecycleBin
{
    private readonly Serilog.ILogger _log;

    public RecycleBin(bool dryRun, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        DryRun = dryRun;
        _log = log;
    }

    /// <summary>When true, Phase 7 actions report success without changing anything.</summary>
    public bool DryRun { get; }

    /// <summary>Returns the size and item count of the Recycle Bin on driveRoot (for example "C:\").
    /// Throws InvalidOperationException when the shell call fails.</summary>
    public (long Bytes, long Items) Query(string driveRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(driveRoot);
        var info = new NativeMethods.SHQUERYRBINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>(),
        };

        int hresult = NativeMethods.SHQueryRecycleBinW(driveRoot, ref info);
        if (hresult != 0)
        {
            _log.Warning("SHQueryRecycleBinW failed for {DriveRoot} with 0x{HResult:X8}.", driveRoot, hresult);
            throw new InvalidOperationException($"Could not read the Recycle Bin on {driveRoot}.");
        }

        return (info.i64Size, info.i64NumItems);
    }
}
