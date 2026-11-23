using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Serilog;
using StoragePilot.Core.Native;
using StoragePilot.Core.Policy;

namespace StoragePilot.App.Services;

/// <summary>Restart as administrator through UAC (§16.6). The worker is not used here.</summary>
public sealed class ElevationService
{
    private readonly ILogger _log;

    public ElevationService(ILogger log, PolicySettings policy)
    {
        _log = log;
        CanRestartElevated = !System.Environment.IsPrivilegedProcess && !policy.DisableElevation;
    }

    /// <summary>False when the process is already elevated or policy.DisableElevation is set (19.1).</summary>
    public bool CanRestartElevated { get; }

    public void RestartElevated()
    {
        if (!CanRestartElevated)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(System.Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Win32Constants.ERROR_CANCELLED)
        {
            // The user declined UAC. Nothing else happens.
            _log.Information("The administrator prompt was cancelled");
            return;
        }

        Application.Current?.Shutdown();
    }
}
