using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>Drive health levels (§18.6, SCR-01).</summary>
public enum DriveHealth { Healthy, Low, Critical }

/// <summary>Home page (SCR-01). Health thresholds come from policy (19.2).</summary>
public sealed partial class HomeViewModel : ObservableObject, INavigationAware
{
    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly ElevationService _elevation;
    private readonly DialogService _dialogs;
    private readonly PolicySettings _policy;
    private readonly ILogger _log;

    public HomeViewModel(AppState state, NavigationService navigation, ElevationService elevation, DialogService dialogs,
                         PolicySettings policy, ILogger log)
    {
        _policy = policy;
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

    /// <summary>"12.4 gigabytes free of 256 gigabytes" for screen readers (§18.8 Phase 10 pass).</summary>
    [ObservableProperty] private string _driveSpeechText = string.Empty;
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
                DriveSpeechText = SizeFormatter.FormatForSpeech(FreeBytes) + " free of " + SizeFormatter.FormatForSpeech(TotalBytes);
                Health = ComputeHealth(volume, _policy);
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

    /// <summary>§18.6 and 19.2: Critical below 10 GB or the policy critical percent; Low below 25 GB or the policy low percent.
    /// The same rule as ReportBuilder.HealthOf, so Home and the report always agree.</summary>
    public static DriveHealth ComputeHealth(VolumeInfo volume, PolicySettings policy) =>
        ReportBuilder.HealthOf(volume, policy) switch
        {
            "Critical" => DriveHealth.Critical,
            "Low" => DriveHealth.Low,
            _ => DriveHealth.Healthy,
        };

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
