using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;

namespace StoragePilot.App.ViewModels;

/// <summary>Shell view model: owns navigation, the selected nav item, the banner list and the status bar (§18.4).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const string StatusSeparator = "  ·  ";

    private readonly AppState _state;
    private readonly DialogService _dialogs;
    private readonly SettingsService _settings;
    private readonly PolicySettings _policy;
    private readonly ILogger _log;

    /// <summary>True while the shell itself sets CurrentSection to match the page, so that does not navigate again.</summary>
    private bool _syncingSection;

    public MainViewModel(AppState state, NavigationService navigation, DialogService dialogs, SettingsService settings,
                         PolicySettings policy, ILogger log)
    {
        _policy = policy;
        _state = state;
        _dialogs = dialogs;
        _settings = settings;
        _log = log;
        Navigation = navigation;
        Navigation.PropertyChanged += OnNavigationChanged;
        _state.PropertyChanged += (_, _) =>
        {
            RefreshBanners();
            RefreshStatus();
            OnPropertyChanged(nameof(CanOpenExplore));
        };
        RefreshStatus();
    }

    public NavigationService Navigation { get; }

    public ObservableCollection<BannerViewModel> Banners { get; } = new();

    /// <summary>Explore needs a scan (§18.4).</summary>
    public bool CanOpenExplore => _state.Scan is not null;

    /// <summary>
    /// The selected nav item (§18.4). The nav list binds its SelectedValue here. When the user picks an item, the shell
    /// navigates to it. When a page navigates on its own (Analyze, Scan done, Show in Explore), this follows the page.
    /// </summary>
    [ObservableProperty] private NavSection _currentSection = NavSection.Home;

    /// <summary>Status bar line: "C: 6.2 GB free of 237 GB · Standard user · Last scan 11/24/2026 9:41 AM" (FS §8).</summary>
    [ObservableProperty] private string _statusText = "";

    partial void OnCurrentSectionChanged(NavSection value)
    {
        if (!_syncingSection)
        {
            _ = NavigateToSectionAsync(value);
        }
    }

    /// <summary>The nav item a page belongs to. Null for a page the shell does not know.</summary>
    private static NavSection? SectionFor(object? page) => page switch
    {
        HomeViewModel => NavSection.Home,
        ScanViewModel or PlanViewModel or ProgressViewModel or ResultsViewModel => NavSection.CleanUp,
        ExploreViewModel => NavSection.Explore,
        HistoryViewModel => NavSection.History,
        SettingsViewModel => NavSection.Settings,
        _ => null,
    };

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NavigationService.CurrentPage))
        {
            SyncSectionToPage();
        }
    }

    /// <summary>Selects the nav item of the page on screen, without navigating.</summary>
    private void SyncSectionToPage()
    {
        if (SectionFor(Navigation.CurrentPage) is not NavSection section)
        {
            return;
        }

        _syncingSection = true;
        try
        {
            CurrentSection = section;
        }
        finally
        {
            _syncingSection = false;
        }
    }

    /// <summary>Runs when the user picks a nav item. Every Navigate method catches and reports its own errors.</summary>
    private async Task NavigateToSectionAsync(NavSection section)
    {
        switch (section)
        {
            case NavSection.Home:
                await NavigateHomeAsync();
                break;
            case NavSection.CleanUp:
                await NavigateCleanupAsync();
                break;
            case NavSection.Explore:
                await NavigateExploreAsync();
                break;
            case NavSection.History:
                await NavigateHistoryAsync();
                break;
            case NavSection.Settings:
                await NavigateSettingsAsync();
                break;
        }

        // A refused or failed navigation leaves the old page on screen. Select its item again.
        SyncSectionToPage();
    }

    /// <summary>Rebuilds the status bar line from AppState. Parts that are not known yet are left out.</summary>
    private void RefreshStatus()
    {
        try
        {
            var parts = new List<string>(3);

            VolumeInfo? volume = _state.Volume;
            if (volume is not null)
            {
                string drive = volume.RootPath.TrimEnd(Path.DirectorySeparatorChar);
                parts.Add($"{drive} {SizeFormatter.Format(volume.FreeBytes)} free of {SizeFormatter.Format(volume.TotalBytes)}");
            }

            if (_state.Environment is { } environment)
            {
                parts.Add(environment.IsElevated ? "Administrator" : "Standard user");
            }

            ScanResult? scan = _state.Scan;
            if (scan is null)
            {
                parts.Add("No scan yet");
            }
            else
            {
                string text = "Last scan " + scan.StartedUtc.ToLocalTime().ToString("g");
                parts.Add(scan.IsStale ? text + " (out of date)" : text);
            }

            StatusText = string.Join(StatusSeparator, parts);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not refresh the status bar");
        }
    }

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
