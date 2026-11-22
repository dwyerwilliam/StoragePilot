using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Serilog;
using StoragePilot.Core.Native;

namespace StoragePilot.App.Services;

/// <summary>Opens Explorer, the clipboard and the Properties dialog (§18.4.1).</summary>
public sealed class ShellService
{
    private readonly ILogger _log;

    public ShellService(ILogger log)
    {
        _log = log;
    }

    /// <summary>Opens the parent folder with the item selected. ILCreateFromPathW + SHOpenFolderAndSelectItems + ILFree.</summary>
    public void OpenFolderAndSelect(string path)
    {
        IntPtr pidl = NativeMethods.ILCreateFromPathW(path);
        if (pidl == IntPtr.Zero)
        {
            _log.Warning("Could not create a shell item for {Path}", path);
            return;
        }

        try
        {
            int hresult = NativeMethods.SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0);
            if (hresult < 0)
            {
                _log.Warning("Explorer could not select {Path}: HRESULT {HResult}", path, hresult);
            }
        }
        finally
        {
            NativeMethods.ILFree(pidl);
        }
    }

    /// <summary>Opens a folder in Explorer. Process.Start is allowed only in this file and ElevationService (§22.4).</summary>
    public void OpenFolder(string folderPath)
    {
        Process.Start(new ProcessStartInfo(folderPath) { UseShellExecute = true });
    }

    /// <summary>Copies the path to the clipboard. UI thread only.</summary>
    public void CopyPath(string path)
    {
        try
        {
            Clipboard.SetText(path);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ExternalException)
        {
            _log.Warning(ex, "The clipboard is busy. Path not copied: {Path}", path);
        }
    }

    /// <summary>The main window handle, read on the UI thread. IntPtr.Zero when there is no window.</summary>
    public IntPtr MainWindowHandle => Application.Current?.MainWindow is { } window
        ? new WindowInteropHelper(window).Handle
        : IntPtr.Zero;

    /// <summary>Opens an https link in the default browser. Used only for the helpdesk link (SCR-06).</summary>
    public void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    /// <summary>Shows the Windows Properties dialog for a file or folder.</summary>
    public void ShowProperties(string path)
    {
        IntPtr owner = Application.Current?.MainWindow is { } window
            ? new WindowInteropHelper(window).Handle
            : IntPtr.Zero;
        NativeMethods.SHObjectProperties(owner, Win32Constants.SHOP_FILEPATH, path, null);
    }
}
