using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>Plan page (SCR-03). Shows the findings of the last scan and starts a cleanup after confirmation.</summary>
public sealed partial class PlanViewModel : ObservableObject, INavigationAware
{
    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly ShellService _shell;
    private readonly PreconditionChecker _preconditions;
    private readonly PolicySettings _policy;
    private readonly SettingsService _settings;
    private readonly DialogService _dialogs;
    private readonly ReportBuilder _reports;
    private readonly ReportExporter _exporter;
    private readonly ILogger _log;
    private bool _hasSelection;

    /// <summary>The findings list the rows were built from (Phase 10 fix: keeps the user's choices between visits).</summary>
    private IReadOnlyList<Finding>? _loadedFindings;

    /// <summary>The ShowNothingFound value the rows were built with.</summary>
    private bool _loadedShowNothingFound;

    /// <summary>False when policy turns cleaning off (ReportOnly). The Clean selected button is hidden then (19.2).</summary>
    public bool IsCleaningAllowed => !_policy.ReportOnly;

    public PlanViewModel(AppState state, NavigationService navigation, ShellService shell,
                         PreconditionChecker preconditions, PolicySettings policy, SettingsService settings,
                         DialogService dialogs, ReportBuilder reports, ReportExporter exporter, ILogger log)
    {
        _state = state;
        _navigation = navigation;
        _shell = shell;
        _preconditions = preconditions;
        _policy = policy;
        _settings = settings;
        _dialogs = dialogs;
        _reports = reports;
        _exporter = exporter;
        _log = log;

        Sections =
        [
            new PlanSectionViewModel("Recommended", SafetyLevel.Safe, string.Empty, isExpanded: true),
            new PlanSectionViewModel("Review", SafetyLevel.Review, "Check these first. Each one is off by default.", isExpanded: true),
            new PlanSectionViewModel("Advanced", SafetyLevel.Advanced, "These can affect IT tools or troubleshooting. You must confirm each one.", isExpanded: true),
            new PlanSectionViewModel("Explains your space", SafetyLevel.InfoOnly, "For information only. Nothing here is removed.", isExpanded: false),
        ];
    }

    public ObservableCollection<PlanSectionViewModel> Sections { get; }

    [ObservableProperty] private bool _hasFindings;

    [ObservableProperty] private string _emptyText = string.Empty;

    [ObservableProperty] private string _totalSelectedText = "0 bytes";

    /// <summary>"Selected: " in words for screen readers (§18.8 Phase 10 pass).</summary>
    [ObservableProperty] private string _totalSelectedSpeechText = "Selected: 0 bytes";

    [ObservableProperty] private string _projectedFreeText = string.Empty;

    [ObservableProperty] private bool _hasUnknownSelected;

    [ObservableProperty] private string _recycleBinFootnote = string.Empty;

    [ObservableProperty] private string _policyFooterText = string.Empty;

    [ObservableProperty] private FindingViewModel? _selectedFinding;

    public Task OnNavigatedToAsync()
    {
        if (_state.Findings is null)
        {
            // After a cleanup the findings are dropped (ProgressViewModel), so the old plan can never be cleaned twice.
            EmptyText = _state.Scan?.IsStale == true
                ? "You cleaned up since the last scan. Analyze again to see what is left."
                : "Scan your PC to see what can be cleaned.";
            foreach (PlanSectionViewModel section in Sections)
            {
                section.Findings.Clear();
            }

            _loadedFindings = null;
            SelectedFinding = null;
            HasFindings = false;
            RecalculateHeader();
            return Task.CompletedTask;
        }

        // Rebuild the rows only when the findings or the "show nothing found" setting changed.
        // Otherwise the user's ticks, the retried statuses and the open details panel are kept (Phase 10 fix).
        if (!ReferenceEquals(_state.Findings, _loadedFindings)
            || _settings.Current.ShowNothingFound != _loadedShowNothingFound)
        {
            Load(_state.Findings);
        }
        else
        {
            RecalculateHeader();
        }

        // "Why is this here?" in Explore asks for one finding's details (§18.6).
        if (_state.FocusRuleId is { } ruleId)
        {
            _state.FocusRuleId = null;
            FindingViewModel? row = Sections.SelectMany(section => section.Findings)
                .FirstOrDefault(finding => finding.Finding.Rule.Id == ruleId);
            if (row is not null)
            {
                ShowDetails(row);
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>Rebuilds the sections. Policy-disabled and not-applicable findings are never shown (§18.6).</summary>
    private void Load(IReadOnlyList<Finding> findings)
    {
        foreach (PlanSectionViewModel section in Sections)
        {
            section.Findings.Clear();
        }

        bool showNothingFound = _settings.Current.ShowNothingFound;
        _loadedFindings = findings;
        _loadedShowNothingFound = showNothingFound;
        int turnedOff = 0;
        foreach (Finding finding in findings)
        {
            if (finding.Status == FindingStatus.DisabledByPolicy)
            {
                turnedOff++;
                continue;
            }

            if (finding.Status == FindingStatus.NotApplicable
                || (finding.Status == FindingStatus.NothingFound && !showNothingFound))
            {
                continue;
            }

            PlanSectionViewModel section = Sections.First(s => s.Level == finding.Rule.Safety);
            section.Findings.Add(new FindingViewModel(finding, _policy, Retry, ShowDetails, RecalculateHeader));
        }

        foreach (PlanSectionViewModel section in Sections)
        {
            section.RefreshTotal();
        }

        PolicyFooterText = turnedOff == 0 ? string.Empty : $"{turnedOff} items are turned off by your organization";
        HasFindings = Sections.Any(section => section.Findings.Count > 0);
        EmptyText = HasFindings ? string.Empty : "No cleanup items were found on this PC.";
        RecalculateHeader();
    }

    /// <summary>Header totals: selected bytes, unknown sizes, projected free space and the Recycle Bin footnote.</summary>
    private void RecalculateHeader()
    {
        long selected = 0;
        long recycleBin = 0;
        bool unknown = false;
        foreach (PlanSectionViewModel section in Sections)
        {
            foreach (FindingViewModel finding in section.Findings)
            {
                long bytes = finding.SelectedBytes;
                selected += bytes;
                unknown |= finding.HasUnknownSelected;
                if (bytes > 0 && finding.MovesToRecycleBin)
                {
                    recycleBin += bytes;
                }
            }
        }

        _hasSelection = Sections.Any(section => section.Findings.Any(finding => finding.IsSelectable && finding.IsSelected));
        CleanCommand.NotifyCanExecuteChanged();

        TotalSelectedText = SizeFormatter.Format(selected);
        TotalSelectedSpeechText = "Selected: " + SizeFormatter.FormatForSpeech(selected);
        ProjectedFreeText = SizeFormatter.Format((_state.Volume?.FreeBytes ?? 0) + selected);
        HasUnknownSelected = unknown;
        RecycleBinFootnote = recycleBin > 0
            ? $"Includes {SizeFormatter.Format(recycleBin)} moved to the Recycle Bin. Empty it to free that space."
            : string.Empty;
    }

    /// <summary>Re-checks the preconditions of one finding and updates its status in place.</summary>
    private void Retry(FindingViewModel row)
    {
        EnvironmentInfo? env = _state.Environment;
        if (env is null)
        {
            return;
        }

        Finding current = row.Finding;
        PreconditionResult check = _preconditions.Check(current.Rule, env);
        FindingStatus status = !check.Satisfied
            ? FindingStatus.Blocked
            : current.Rule.Scope == RuleScope.Machine && !env.IsElevated && current.Rule.Safety != SafetyLevel.InfoOnly
                ? FindingStatus.NeedsAdmin
                : FindingStatus.Available;

        row.UpdateFinding(current with
        {
            Status = status,
            BlockReason = check.Satisfied ? null : check.BlockReason,
        });
    }

    private void ShowDetails(FindingViewModel row)
    {
        SelectedFinding = row;
    }

    /// <summary>Builds the plan from the selected rows, asks for confirmation, then opens Progress (18.6).</summary>
    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task CleanAsync()
    {
        EnvironmentInfo? env = _state.Environment;
        if (env is null)
        {
            return;
        }

        var selections = new List<(Finding Finding, IReadOnlyList<FindingItem>? SelectedItems)>();
        var chosen = new List<Finding>();
        foreach (PlanSectionViewModel section in Sections)
        {
            foreach (FindingViewModel row in section.Findings)
            {
                if (!row.IsSelectable)
                {
                    continue;
                }

                if (row.IsPerItem)
                {
                    IReadOnlyList<FindingItem> items = row.Items.Where(item => item.IsSelected).Select(item => item.Item).ToList();
                    if (items.Count == 0)
                    {
                        continue;
                    }

                    selections.Add((row.Finding, items));
                }
                else if (row.IsSelected)
                {
                    selections.Add((row.Finding, null));
                }
                else
                {
                    continue;
                }

                chosen.Add(row.Finding);
            }
        }

        if (selections.Count == 0)
        {
            return;
        }

        CleanupPlan plan = CleanupPlanBuilder.Build(selections, env, _settings.Current.PersonalFilesMode, _settings.Current.Exclusions);
        if (!_dialogs.ShowConfirmCleanup(new ConfirmViewModel(plan, chosen)))
        {
            return;
        }

        _state.PendingPlan = plan;
        await _navigation.NavigateTo<ProgressViewModel>();
    }

    /// <summary>Clean selected is enabled only when something is selected and no cleanup is running.</summary>
    /// <summary>Also false for an out-of-date scan: a plan from before a cleanup must never run again.</summary>
    public bool CanClean => _hasSelection && !_state.IsCleanupRunning && _state.Findings is not null
                            && _state.Scan?.IsStale != true;

    /// <summary>The empty state's "Analyze again" button (and the first scan when there is none).</summary>
    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        try
        {
            await _navigation.NavigateTo<ScanViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not start a scan from the Plan");
        }
    }

    [RelayCommand]
    private void CloseDetails()
    {
        SelectedFinding = null;
    }

    /// <summary>Saves a report of the current findings with no cleanup, like the CLI's report (§18.6 Plan "Export report").</summary>
    [RelayCommand]
    private void ExportReport()
    {
        var scan = _state.Scan;
        var env = _state.Environment;
        if (scan is null || env is null)
        {
            _dialogs.ShowInfo("Scan your PC before you export a report.");
            return;
        }

        _exporter.Export(_reports.Build(scan, env, _state.Findings ?? Array.Empty<Finding>(), null, DateTime.UtcNow));
    }

    [RelayCommand]
    private void OpenItemFolder(FindingItemViewModel item)
    {
        try
        {
            _shell.OpenFolderAndSelect(item.Item.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            _log.Warning(ex, "Could not open the folder of {Path}", item.Item.Path);
        }
    }

    /// <summary>Opens Explore on the item selected in the details list, or on the finding's first item (§18.6).
    /// Explore consumes AppState.FocusNode: it zooms the treemap to that folder and selects the node.</summary>
    [RelayCommand]
    private async Task ShowInExploreAsync(FindingItemViewModel? item)
    {
        string? path = item?.Item.Path ?? SelectedFinding?.Finding.Items.FirstOrDefault()?.Path;
        if (_state.Scan is not null && path is not null)
        {
            _state.FocusNode = _state.Scan.FindNode(path);
        }

        await _navigation.NavigateTo<ExploreViewModel>();
    }
}
