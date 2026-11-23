using System.Runtime.InteropServices;
using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;
using static StoragePilot.Core.Native.Win32Constants;

namespace StoragePilot.Core.Cleanup;

/// <summary>Recycle Bin access (TECHNICAL_SPEC 15.3). The only class that calls SHFileOperationW, SHEmptyRecycleBinW and
/// SHQueryRecycleBinW. Only the interactive user's UI process may use it; the worker never recycles.
/// Tests construct it with dryRun: true only.</summary>
public sealed class RecycleBin
{
    private const ushort RecycleFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING);
    private const int MaxPathLength = 260;

    private readonly Serilog.ILogger _log;

    public RecycleBin(bool dryRun, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        DryRun = dryRun;
        _log = log;
    }

    /// <summary>When true, actions report success without changing anything.</summary>
    public bool DryRun { get; }

    /// <summary>Moves one file to the Recycle Bin. The caller must pass the verdict from PathSafetyGuard.CheckDelete or
    /// CheckManualRecycle; a denied verdict is never executed.</summary>
    internal DeleteOutcome MoveToRecycleBin(string fullPath, SafetyVerdict verdict, IntPtr ownerWindow)
    {
        if (!verdict.Allowed)
        {
            return new DeleteOutcome(false, SkipReason.Protected, verdict.Reason);
        }

        // SHFileOperationW does not support long paths.
        if (fullPath.Length >= MaxPathLength)
        {
            return new DeleteOutcome(false, SkipReason.PathTooLong, null);
        }

        if (DryRun)
        {
            return new DeleteOutcome(true, null, "dry run");
        }

        int resultCode = 0;
        bool anyAborted = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var operation = new NativeMethods.SHFILEOPSTRUCTW
                {
                    hwnd = ownerWindow,
                    wFunc = FO_DELETE,
                    pFrom = fullPath + "\0",
                    fFlags = RecycleFlags,
                };
                resultCode = NativeMethods.SHFileOperationW(ref operation);
                anyAborted = operation.fAnyOperationsAborted;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            _log.Error(failure, "SHFileOperationW threw for {Path}.", fullPath);
            return new DeleteOutcome(false, SkipReason.Other, failure.Message);
        }

        // These are legacy shell codes, not Win32 error codes. A non-zero code does not prove that nothing moved: Windows
        // Defender's Controlled folder access, for example, can report 0x78 after the folder is already in the Recycle Bin.
        bool sourceStillExists = true;
        if (resultCode != 0)
        {
            sourceStillExists = File.Exists(fullPath) || Directory.Exists(fullPath);
            _log.Warning("SHFileOperationW returned 0x{Code:X8} for {Path}. The item is {State}.", resultCode, fullPath,
                sourceStillExists ? "still there" : "gone (in the Recycle Bin)");
        }

        return InterpretShellResult(resultCode, anyAborted, sourceStillExists);
    }

    /// <summary>Legacy shell code DE_ACCESSDENIEDSRC: security settings denied access to the source.</summary>
    internal const int AccessDeniedSourceCode = 0x78;

    internal const string SecurityBlockedMessage =
        "Windows security blocked the move. If Controlled folder access is on, allow Storage Pilot in Windows Security, or move the item in File Explorer.";

    /// <summary>Maps the result of SHFileOperationW to an outcome (15.3). Checked after the call: an item that is gone was moved,
    /// whatever code Windows returned.</summary>
    internal static DeleteOutcome InterpretShellResult(int resultCode, bool anyAborted, bool sourceStillExists)
    {
        if (anyAborted)
        {
            return new DeleteOutcome(false, SkipReason.CancelledByUser, "The Recycle Bin move was declined.");
        }

        if (resultCode == 0)
        {
            return new DeleteOutcome(true, null, null);
        }

        if (!sourceStillExists)
        {
            return new DeleteOutcome(true, null, $"Windows reported 0x{resultCode:X8}, but the item is in the Recycle Bin.");
        }

        return resultCode == AccessDeniedSourceCode
            ? new DeleteOutcome(false, SkipReason.AccessDenied, SecurityBlockedMessage)
            : new DeleteOutcome(false, SkipReason.Other, $"Windows couldn't move this to the Recycle Bin (code 0x{resultCode:X8}).");
    }

    /// <summary>Returns the size and item count of the Recycle Bin on driveRoot (for example "C:\").
    /// Throws InvalidOperationException when the shell call fails. Runs in dry-run mode too (it changes nothing).</summary>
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

    /// <summary>Empties the Recycle Bin of driveRoot. E_UNEXPECTED means the bin is already empty, which counts as success.</summary>
    public bool Empty(string driveRoot, IntPtr ownerWindow)
    {
        ArgumentException.ThrowIfNullOrEmpty(driveRoot);
        if (DryRun)
        {
            return true;
        }

        int hresult = NativeMethods.SHEmptyRecycleBinW(ownerWindow, driveRoot, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (hresult == 0 || hresult == E_UNEXPECTED)
        {
            return true;
        }

        _log.Warning("SHEmptyRecycleBinW failed for {DriveRoot} with 0x{HResult:X8}.", driveRoot, hresult);
        return false;
    }
}
