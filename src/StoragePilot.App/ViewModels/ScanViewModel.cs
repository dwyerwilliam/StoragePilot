using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Scanning;

namespace StoragePilot.App.ViewModels;

/// <summary>Scan page (SCR-02). Transient: a new instance is created for every scan.</summary>
public sealed partial class ScanViewModel : ObservableObject, INavigationAware
{
    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly DialogService _dialogs;
    private readonly Scanner _scanner;
    private readonly IKnownPaths _knownPaths;
    private readonly RuleEvaluator _evaluator;
    private readonly EnvironmentDetector _detector;
    private readonly SettingsService _settings;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Progress<ScanProgress> _progress;   // created on the UI thread (G-09, G-10)
    private readonly PolicySettings _policy;

    public ScanViewModel(AppState state, NavigationService navigation, DialogService dialogs,
                         Scanner scanner, IKnownPaths knownPaths, RuleEvaluator evaluator,
                         EnvironmentDetector detector, SettingsService settings,
                         PolicySettings policy, ILogger log)
    {
        _policy = policy;
        _state = state;
        _navigation = navigation;
        _dialogs = dialogs;
        _scanner = scanner;
        _knownPaths = knownPaths;
        _evaluator = evaluator;
        _detector = detector;
        _settings = settings;
        _log = log;
        _progress = new Progress<ScanProgress>(OnProgress);
    }

    [ObservableProperty] private double _fraction;
    [ObservableProperty] private string _filesText = "0 files";
    [ObservableProperty] private string _foldersText = "0 folders";
    [ObservableProperty] private string _sizeFoundText = "0 bytes";
    [ObservableProperty] private string _elapsedText = "0:00";
    [ObservableProperty] private string _currentPathText = "";
    [ObservableProperty] private string _deniedText = "";

    public async Task OnNavigatedToAsync()
    {
        try
        {
            EnvironmentInfo? environment = _state.Environment;
            var options = new ScanOptions
            {
                RootPath = PathUtil.SystemDriveRoot,
                IsElevated = System.Environment.IsPrivilegedProcess,
                KnownPaths = _knownPaths,
                OneDriveRoots = environment?.OneDriveAccounts.Select(a => a.UserFolder).ToList() ?? [],
            };

            ScanResult result = await _scanner.ScanAsync(options, _progress, _cancellation.Token);

            _state.Scan = result;
            _state.Volume = result.Volume;

            using Process self = Process.GetCurrentProcess();
            long peakMb = self.PeakWorkingSet64 / (1024 * 1024);
            _log.Information(
                "Scan finished in {Seconds:F1} s: {Files} files, {Folders} folders, elevated {Elevated}, peak working set {PeakMb} MB",
                result.Duration.TotalSeconds, result.FilesScanned, result.DirectoriesScanned, result.WasElevated, peakMb);

            // §18.6: evaluate the rules, then show the Plan.
            EnvironmentInfo env = _state.Environment
                ?? await _detector.DetectAsync(_cancellation.Token);
            _state.Findings = await _evaluator.EvaluateAsync(result, env, BuildEvaluationOptions(), _cancellation.Token);

            await _navigation.NavigateTo<PlanViewModel>();
        }
        catch (OperationCanceledException)
        {
            _log.Information("The scan was cancelled");
            await GoHomeAsync();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "The scan failed");
            _dialogs.ShowError("The scan could not finish. Details are in the log file.");
            await GoHomeAsync();
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _cancellation.Cancel();
    }

    /// <summary>Builds the evaluator inputs from the saved settings (§18.6.1).</summary>
    private EvaluationOptions BuildEvaluationOptions()
    {
        UserSettings settings = _settings.Current;
        return new EvaluationOptions
        {
            // Policy exclusions are never shown as cleanable (19.2).
            UserExclusions = settings.Exclusions.Concat(_policy.ExcludedPaths).ToList(),
            MinAgeOverrides = new Dictionary<string, int>(settings.MinAgeOverrides),
            LargeFileThresholdBytes = settings.LargeFileThresholdBytes,
        };
    }

    private async Task GoHomeAsync()
    {
        try
        {
            await _navigation.NavigateTo<HomeViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not return to Home after the scan");
        }
    }

    private void OnProgress(ScanProgress progress)
    {
        Fraction = progress.Fraction;
        FilesText = $"{progress.Files:N0} files";
        FoldersText = $"{progress.Directories:N0} folders";
        SizeFoundText = SizeFormatter.Format(progress.AllocatedBytes);
        ElapsedText = progress.Elapsed.ToString(@"m\:ss");
        CurrentPathText = TextShortener.MiddleEllipsis(progress.CurrentPath, 80);
        DeniedText = progress.AccessDenied > 0 ? $"{progress.AccessDenied:N0} folders skipped (access denied)" : "";
    }
}
