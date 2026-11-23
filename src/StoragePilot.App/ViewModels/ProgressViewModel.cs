using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>Progress page (SCR-05). Runs the plan taken from AppState.PendingPlan, then opens Results.</summary>
public sealed partial class ProgressViewModel : ObservableObject, INavigationAware
{
    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly ShellService _shell;
    private readonly CleanupSessionFactory _sessions;
    private readonly RuleCatalog _catalog;
    private readonly ILogger _log;
    private readonly Dictionary<string, ActionRowViewModel> _rowsByRule = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _freedByRule = new(StringComparer.Ordinal);

    public ProgressViewModel(AppState state, NavigationService navigation, ShellService shell, CleanupSessionFactory sessions,
                             RuleCatalog catalog, ILogger log)
    {
        _state = state;
        _navigation = navigation;
        _shell = shell;
        _sessions = sessions;
        _catalog = catalog;
        _log = log;
    }

    public ObservableCollection<ActionRowViewModel> Rows { get; } = new();

    [ObservableProperty] private double _overallFraction;

    [ObservableProperty] private string _freedSoFarText = "0 bytes";

    public async Task OnNavigatedToAsync()
    {
        CleanupPlan? plan = _state.PendingPlan;
        _state.PendingPlan = null;
        if (plan is null || _state.Environment is null || _state.IsCleanupRunning)
        {
            await _navigation.NavigateTo<PlanViewModel>();
            return;
        }

        BuildRows(plan);
        var stop = new CancellationTokenSource();
        _state.CleanupStop = stop;
        _state.IsCleanupRunning = true;
        CleanupSessionResult? result = null;
        try
        {
            CleanupSession session = _sessions.Create(_state.Environment, _shell.MainWindowHandle);
            var progress = new Progress<ActionProgress>(OnProgress);
            result = await session.Runner.RunAsync(plan, session.Context, progress, stop.Token);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "The cleanup session failed.");
        }
        finally
        {
            _state.IsCleanupRunning = false;
            _state.CleanupStop = null;
            stop.Dispose();
        }

        // Files changed (even if the session failed partway), so the old findings describe a disk that no longer
        // exists. Drop them and mark the scan out of date: the next Clean up starts a new Analyze (§18.6).
        // Keep the plan's findings for the Results export before they are dropped (18.5).
        _state.ReportFindings = _state.Findings;
        _state.Findings = null;
        if (_state.Scan is { } staleScan)
        {
            staleScan.IsStale = true;
        }

        if (result is null)
        {
            await _navigation.NavigateTo<PlanViewModel>();
            return;
        }

        foreach (ActionResult actionResult in result.Results)
        {
            if (_rowsByRule.TryGetValue(actionResult.RuleId, out ActionRowViewModel? row))
            {
                row.ApplyResult(actionResult);
            }
        }

        OverallFraction = 1;
        _state.LastCleanup = result;
        await _navigation.NavigateTo<ResultsViewModel>();
    }

    /// <summary>Stop after the current item. The session finishes the item it is on, then stops (FR-CLN-13).</summary>
    [RelayCommand]
    private void Stop()
    {
        _state.CleanupStop?.Cancel();
    }

    private void BuildRows(CleanupPlan plan)
    {
        Rows.Clear();
        _rowsByRule.Clear();
        _freedByRule.Clear();
        foreach (CleanupAction action in plan.Actions)
        {
            string title = _catalog.Find(action.RuleId)?.Title ?? action.RuleId;
            var row = new ActionRowViewModel(title);
            Rows.Add(row);
            _rowsByRule[action.RuleId] = row;
        }
    }

    /// <summary>Runs on the UI thread, because Progress of T captured the UI context when it was created.</summary>
    private void OnProgress(ActionProgress progress)
    {
        if (_rowsByRule.TryGetValue(progress.RuleId, out ActionRowViewModel? row))
        {
            row.ApplyProgress(progress);
        }

        _freedByRule[progress.RuleId] = progress.BytesFreed;
        FreedSoFarText = SizeFormatter.Format(_freedByRule.Values.Sum());
    }
}
