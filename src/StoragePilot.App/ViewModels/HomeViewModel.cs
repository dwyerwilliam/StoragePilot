using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>Drive health levels (§18.6, SCR-01).</summary>
public enum DriveHealth { Healthy, Low, Critical }

/// <summary>Home page (SCR-01). Health thresholds are constants in Phase 5; policy values arrive in Phase 9.</summary>
public sealed partial class HomeViewModel : ObservableObject, INavigationAware
{
    public const double LowSpacePercent = 15;
    public const double CriticalSpacePercent = 5;
    private const long LowSpaceBytes = 25L * 1024 * 1024 * 1024;
    private const long CriticalSpaceBytes = 10L * 1024 * 1024 * 1024;

    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly ElevationService _elevation;
    private readonly DialogService _dialogs;
    private readonly ILogger _log;

    public HomeViewModel(AppState state, NavigationService navigation, ElevationService elevation, DialogService dialogs, ILogger log)
    {
        _state = state;
        _navigation = navigation;
        _elevation = elevation;
        _dialogs = dialogs;
        _log = log;
        _state.PropertyChanged += (_, _) => Refresh();
    }

    [ObservableProperty] private DriveHealth _health = DriveHealth.Healthy;
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private long _totalBytes;
    [ObservableProperty] private long _freeBytes;
    [ObservableProperty] private string _accountText = "";
    [ObservableProperty] private bool _isDetecting = true;

    /// <summary>True once the environment check has finished. Drives the "Checking this PC…" text.</summary>
    public bool IsDetected => !IsDetecting;

    partial void OnIsDetectingChanged(bool value) => OnPropertyChanged(nameof(IsDetected));
    [ObservableProperty] private bool _hasScan;
    [ObservableProperty] private string _lastScanText = "";

    public ObservableCollection<string> ManagementLines { get; } = new();

    public bool CanRestartElevated => _elevation.CanRestartElevated;

    public Task OnNavigatedToAsync()
    {
        try
        {
            // Free space changes all the time, so read the system drive on every visit (UI thread, metadata only).
            _state.Volume = VolumeInfo.Read(PathUtil.SystemDriveRoot);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not read the system drive");
        }

        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>Rebuilds every displayed value from AppState. Runs on the UI thread.</summary>
    public void Refresh()
    {
        try
        {
            VolumeInfo? volume = _state.Volume;
            if (volume is not null)
            {
                TotalBytes = volume.TotalBytes;
                FreeBytes = volume.FreeBytes;
                Health = ComputeHealth(volume);
                HealthText = Health switch
                {
                    DriveHealth.Critical => "Critically low on free space",
                    DriveHealth.Low => "Low on free space",
                    _ => "Enough free space",
                };
            }

            EnvironmentInfo? environment = _state.Environment;
            IsDetecting = environment is null;
            if (environment is not null)
            {
                AccountText = BuildAccountText(environment);
                RebuildManagementLines(environment.Management);
            }

            HasScan = _state.Scan is not null;
            LastScanText = BuildLastScanText(_state.Scan);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not refresh the Home page");
        }
    }

    /// <summary>§18.6: Critical below 10 GB or 5%; Low below 25 GB or 15%.</summary>
    public static DriveHealth ComputeHealth(VolumeInfo volume)
    {
        if (volume.FreeBytes < CriticalSpaceBytes || volume.FreePercent < CriticalSpacePercent)
        {
            return DriveHealth.Critical;
        }

        if (volume.FreeBytes < LowSpaceBytes || volume.FreePercent < LowSpacePercent)
        {
            return DriveHealth.Low;
        }

        return DriveHealth.Healthy;
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        try
        {
            await _navigation.NavigateTo<ScanViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not start the scan");
            _dialogs.ShowError("Storage Pilot could not start the scan. Details are in the log file.");
        }
    }

    [RelayCommand]
    private async Task ExploreAsync()
    {
        if (!HasScan)
        {
            return;
        }

        try
        {
            await _navigation.NavigateTo<ExploreViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not open Explore");
            _dialogs.ShowError("Storage Pilot could not open the explorer. Details are in the log file.");
        }
    }

    [RelayCommand]
    private void RestartElevated()
    {
        try
        {
            if (!_dialogs.Confirm("Storage Pilot",
                    "Storage Pilot will close and reopen with administrator rights. Your current scan will be lost."))
            {
                return;
            }

            _elevation.RestartElevated();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Restart as administrator failed");
            _dialogs.ShowError("Storage Pilot could not restart as administrator. Details are in the log file.");
        }
    }

    private static string BuildAccountText(EnvironmentInfo environment)
    {
        string text = environment.InteractiveUser is { } user
            ? $"Signed in as {user.DisplayName}"
            : $"Running as {environment.ProcessUserName}";

        if (environment.IsOverTheShoulder)
        {
            text += $". Running as {environment.ProcessUserName}";
        }

        return text;
    }

    private static string BuildLastScanText(ScanResult? scan)
    {
        if (scan is null)
        {
            return "No scan yet. Analyze to see what fills this drive.";
        }

        string text = "Last scan: " + scan.StartedUtc.ToLocalTime().ToString("g");
        return scan.IsStale ? text + " (out of date)" : text;
    }

    /// <summary>§18.6: management lines in the spec order. Empty means a personal PC.</summary>
    private void RebuildManagementLines(ManagementSignals signals)
    {
        ManagementLines.Clear();

        if (signals.DomainJoined)
        {
            ManagementLines.Add("Domain joined: " + (signals.DomainName ?? "yes"));
        }

        if (signals.EntraJoined)
        {
            ManagementLines.Add("Microsoft Entra joined" + (signals.EntraTenantName is null ? "" : ": " + signals.EntraTenantName));
        }

        if (signals.IntuneEnrolled)
        {
            ManagementLines.Add("Intune enrolled");
        }

        if (signals.IntuneManagementExtension)
        {
            ManagementLines.Add("Intune Management Extension installed");
        }

        if (signals.ConfigMgrClient)
        {
            ManagementLines.Add("Configuration Manager client");
        }

        if (signals.PatchMyPc)
        {
            ManagementLines.Add("Patch My PC");
        }

        if (signals.WsusConfigured)
        {
            ManagementLines.Add("WSUS configured");
        }

        if (signals.Tanium)
        {
            ManagementLines.Add("Tanium");
        }

        if (signals.BigFix)
        {
            ManagementLines.Add("BigFix");
        }

        if (signals.FsLogixProfiles)
        {
            ManagementLines.Add("FSLogix profile containers");
        }

        if (signals.CitrixVda || signals.AzureVirtualDesktop)
        {
            ManagementLines.Add("Virtual desktop (VDI)");
        }

        if (ManagementLines.Count == 0)
        {
            ManagementLines.Add("Personal or unmanaged PC");
        }
    }
}
