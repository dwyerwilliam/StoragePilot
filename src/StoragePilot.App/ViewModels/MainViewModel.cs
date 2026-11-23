using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;

namespace StoragePilot.App.ViewModels;

/// <summary>Shell view model: owns navigation and the banner list (§18.4).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppState _state;
    private readonly DialogService _dialogs;
    private readonly SettingsService _settings;
    private readonly PolicySettings _policy;
    private readonly ILogger _log;

    public MainViewModel(AppState state, NavigationService navigation, DialogService dialogs, SettingsService settings,
                         PolicySettings policy, ILogger log)
    {
        _policy = policy;
        _state = state;
        _dialogs = dialogs;
        _settings = settings;
        _log = log;
        Navigation = navigation;
        _state.PropertyChanged += (_, _) =>
        {
            RefreshBanners();
            OnPropertyChanged(nameof(CanOpenExplore));
        };
    }

    public NavigationService Navigation { get; }

    public ObservableCollection<BannerViewModel> Banners { get; } = new();

    /// <summary>Explore needs a scan (§18.4).</summary>
    public bool CanOpenExplore => _state.Scan is not null;

    /// <summary>Shows Home when the window opens (§18.2 step 4).</summary>
    public async Task StartAsync()
    {
        try
        {
            await Navigation.NavigateTo<HomeViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not show the Home page");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    [RelayCommand]
    private async Task NavigateExploreAsync()
    {
        try
        {
            if (CanOpenExplore)
            {
                await Navigation.NavigateTo<ExploreViewModel>();
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Navigation to Explore failed");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    /// <summary>Clean up shows the Plan. With no scan yet, or a scan that is out of date because a cleanup ran since,
    /// it starts a new scan instead, so an old plan can never be cleaned twice (§18.4).</summary>
    [RelayCommand]
    private async Task NavigateCleanupAsync()
    {
        try
        {
            if (_state.Scan is null || _state.Scan.IsStale || _state.Findings is null)
            {
                await Navigation.NavigateTo<ScanViewModel>();
            }
            else
            {
                await Navigation.NavigateTo<PlanViewModel>();
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Navigation to Clean up failed");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    [RelayCommand]
    private async Task NavigateHistoryAsync()
    {
        try
        {
            await Navigation.NavigateTo<HistoryViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Navigation to History failed");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    [RelayCommand]
    private async Task NavigateSettingsAsync()
    {
        try
        {
            await Navigation.NavigateTo<SettingsViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Navigation to Settings failed");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    /// <summary>
    /// Stores the window position for the next start (§18.6). Keeps the previous value when the bounds are not usable.
    /// Never throws, so closing the window always continues.
    /// </summary>
    public void SaveWindowPlacement(double left, double top, double width, double height, bool isMaximized)
    {
        try
        {
            if (!WindowPlacementSettings.IsUsable(left, top, width, height))
            {
                _log.Warning("Window bounds are not usable ({Left}, {Top}, {Width}, {Height}). Keeping the previous placement",
                    left, top, width, height);
                return;
            }

            _settings.Save(_settings.Current with
            {
                Window = new WindowPlacementSettings(left, top, width, height, isMaximized),
            });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not save the window placement. Closing continues");
        }
    }

    /// <summary>False while a cleanup runs. Asks whether to stop after the current item, and never closes mid-item (18.6).</summary>
    public bool CanClose()
    {
        if (!_state.IsCleanupRunning)
        {
            return true;
        }

        if (_dialogs.Confirm("Storage Pilot", "Cleaning is in progress. Stop after the current item?"))
        {
            _state.CleanupStop?.Cancel();
        }

        return false;
    }

    [RelayCommand]
    private async Task NavigateHomeAsync()
    {
        try
        {
            await Navigation.NavigateTo<HomeViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Navigation to Home failed");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    /// <summary>Rebuilds the banner list. Runs on the UI thread because AppState is set there (G-10).</summary>
    public void RefreshBanners()
    {
        try
        {
            Banners.Clear();
            EnvironmentInfo? environment = _state.Environment;

            if (_policy.ReportOnly)
            {
                Banners.Add(new BannerViewModel(BannerKind.ReportOnly,
                    "Your organization turned off cleaning on this PC. Storage Pilot shows what uses space, but it doesn't remove anything."));
            }

            if (environment is not null && environment.IsOverTheShoulder)
            {
                string signedIn = environment.InteractiveUser?.DisplayName ?? "your account";
                Banners.Add(new BannerViewModel(BannerKind.OverTheShoulder,
                    $"Storage Pilot is running as {environment.ProcessUserName}, not as {signedIn}. " +
                    "Your own files are cleaned in your profile. Machine cleanup uses this administrator account."));
            }

            if (_state.Scan?.IsStale == true)
            {
                Banners.Add(new BannerViewModel(BannerKind.StaleScan,
                    "Your scan is out of date after a cleanup. Scan again to see current sizes."));
            }

            if (environment is not null && environment.Management.FsLogixProfiles)
            {
                Banners.Add(new BannerViewModel(BannerKind.FsLogix,
                    "FSLogix profile containers are in use. Profile files are managed by FSLogix. Check with your IT team before you clean them."));
            }

            if (environment is not null &&
                (environment.Management.CitrixVda || environment.Management.AzureVirtualDesktop))
            {
                Banners.Add(new BannerViewModel(BannerKind.VirtualDesktop,
                    "This PC is a virtual desktop. Changes to the system disk may be reset or shared with other users."));
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not refresh the banners");
        }
    }
}
