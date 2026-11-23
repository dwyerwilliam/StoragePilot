using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>Results page (SCR-06): before and after space, one row per action, and the next-step cards.</summary>
public sealed partial class ResultsViewModel : ObservableObject, INavigationAware
{
    private const string RecycleBinRuleId = "user.recycle-bin";
    private const string NeedsAdministratorMessage = "Needs administrator.";
    private const string ApprovalDeclinedMessage = "Administrator approval wasn't given.";

    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly DialogService _dialogs;
    private readonly ShellService _shell;
    private readonly CleanupSessionFactory _sessions;
    private readonly RuleCatalog _catalog;
    private readonly PolicySettings _policy;
    private readonly RecycleBin _recycleBin;
    private readonly ReportBuilder _reports;
    private readonly ReportExporter _exporter;
    private readonly SettingsService _settings;
    private readonly ILogger _log;

    public ResultsViewModel(AppState state, NavigationService navigation, DialogService dialogs, ShellService shell,
                            CleanupSessionFactory sessions, RuleCatalog catalog, PolicySettings policy, RecycleBin recycleBin,
                            ReportBuilder reports, ReportExporter exporter, SettingsService settings, ILogger log)
    {
        _reports = reports;
        _exporter = exporter;
        _settings = settings;
        _state = state;
        _navigation = navigation;
        _dialogs = dialogs;
        _shell = shell;
        _sessions = sessions;
        _catalog = catalog;
        _policy = policy;
        _recycleBin = recycleBin;
        _log = log;
    }

    public ObservableCollection<ActionRowViewModel> Rows { get; } = new();

    [ObservableProperty] private string _headlineText = string.Empty;

    /// <summary>HeadlineText in words for screen readers (§18.8 Phase 10 pass).</summary>
    [ObservableProperty] private string _headlineSpeechText = string.Empty;

    /// <summary>The caption under the headline, shown when the measured gain is far from the expected one.</summary>
    [ObservableProperty] private string _footnoteText = string.Empty;

    [ObservableProperty] private bool _showFootnote;

    [ObservableProperty] private long _totalBytes;

    [ObservableProperty] private long _beforeFreeBytes;

    [ObservableProperty] private long _afterFreeBytes;

    [ObservableProperty] private bool _showEmptyRecycleBin;

    [ObservableProperty] private string _recycleBinText = string.Empty;

    [ObservableProperty] private bool _showItHandoff;

    [ObservableProperty] private string _itHandoffText = string.Empty;

    [ObservableProperty] private bool _showHelpdesk;

    public Task OnNavigatedToAsync()
    {
        Refresh();
        return Task.CompletedTask;
    }

    private void Refresh()
    {
        Rows.Clear();
        CleanupSessionResult? last = _state.LastCleanup;
        if (last is null)
        {
            HeadlineText = "Scan your PC to see what can be cleaned.";
            HeadlineSpeechText = HeadlineText;
            ShowFootnote = false;
            ShowItHandoff = false;
            ShowHelpdesk = false;
            ShowEmptyRecycleBin = false;
            return;
        }

        long freed = last.MeasuredBytesFreed;
        long before = last.FreeBytesBefore;
        long after = last.FreeBytesAfter;
        HeadlineText = freed > 0
            ? $"Free space went from {SizeFormatter.Format(before)} to {SizeFormatter.Format(after)} (+{SizeFormatter.Format(freed)})"
            : "No space was freed.";
        HeadlineSpeechText = freed > 0
            ? $"Free space went from {SizeFormatter.FormatForSpeech(before)} to {SizeFormatter.FormatForSpeech(after)}, plus {SizeFormatter.FormatForSpeech(freed)}"
            : "No space was freed.";

        // The footnote shows when the measured gain differs from the expected gain by more than 10% (§18.6 Results).
        long expected = ExpectedFreedBytes(last);
        FootnoteText = "Other apps also write to C:, so measured results can differ slightly.";
        ShowFootnote = expected > 0 && Math.Abs(freed - expected) > expected / 10;

        TotalBytes = _state.Volume?.TotalBytes ?? 0;
        BeforeFreeBytes = before;
        AfterFreeBytes = after;

        foreach (ActionResult result in last.Results)
        {
            string title = _catalog.Find(result.RuleId)?.Title ?? result.RuleId;
            var row = new ActionRowViewModel(title);
            row.ApplyResult(result);
            Rows.Add(row);
        }

        // IT handoff: an action could not run for lack of administrator rights (18.6).
        // Also shown when policy turned elevation off and a machine finding needs an administrator (19.2).
        ShowItHandoff = last.Results.Any(result => result.Outcome == ActionOutcome.NotRun
                                                   && (result.Message == NeedsAdministratorMessage
                                                       || result.Message == ApprovalDeclinedMessage))
                        || (_policy.DisableElevation
                            && (_state.ReportFindings ?? Array.Empty<Finding>()).Any(finding => finding.Status == FindingStatus.NeedsAdmin));
        string phone = _policy.HelpdeskPhone is null ? string.Empty : $" {_policy.HelpdeskPhone}";
        ItHandoffText = $"Some items need an administrator. Contact {_policy.HelpdeskName}{phone}.";
        ShowHelpdesk = Uri.TryCreate(_policy.HelpdeskUrl, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps;

        RefreshRecycleBin();
    }

    /// <summary>Bytes the cleanup should have freed. Moving files to the Recycle Bin frees no space, so those bytes
    /// count only when personal files are deleted permanently (§18.6 Results).</summary>
    private long ExpectedFreedBytes(CleanupSessionResult last)
    {
        bool personalPermanent = _settings.Current.PersonalFilesMode == DeleteMode.Permanent;
        long expected = 0;
        foreach (ActionResult result in last.Results)
        {
            RuleDefinition? rule = _catalog.Find(result.RuleId);
            if (rule is null)
            {
                continue;
            }

            if (rule.Action.DeleteMode != DeleteMode.RecycleBin || personalPermanent)
            {
                expected += result.BytesFreed;
            }
        }

        return expected;
    }

    /// <summary>Empty Recycle Bin is offered only to the signed-in user, and only when the bin holds something.</summary>
    private void RefreshRecycleBin()
    {
        ShowEmptyRecycleBin = false;
        EnvironmentInfo? env = _state.Environment;
        if (env is null || env.IsOverTheShoulder)
        {
            return;
        }

        try
        {
            (long bytes, long items) = _recycleBin.Query(PathUtil.SystemDriveRoot);
            ShowEmptyRecycleBin = items > 0;
            RecycleBinText = $"The Recycle Bin holds {SizeFormatter.Format(bytes)}. Empty it to free that space.";
        }
        catch (InvalidOperationException ex)
        {
            _log.Warning(ex, "The Recycle Bin could not be read for the results page.");
        }
    }

    /// <summary>Runs the catalog rule for the Recycle Bin as its own session, so it gets the mutex, validation and audit.</summary>
    [RelayCommand]
    private async Task EmptyRecycleBinAsync()
    {
        EnvironmentInfo? env = _state.Environment;
        RuleDefinition? rule = _catalog.Find(RecycleBinRuleId);
        UserProfileInfo? profile = env?.TargetUserProfile;
        if (env is null || rule is null || profile is null || _state.IsCleanupRunning)
        {
            return;
        }

        if (!_dialogs.Confirm("Storage Pilot", "Empty the Recycle Bin? The files in it are deleted permanently and cannot be recovered."))
        {
            return;
        }

        var action = new CleanupAction
        {
            RuleId = rule.Id,
            ActionType = rule.Action.Type,
            Scope = rule.Scope,
            DeleteMode = rule.Action.DeleteMode,
            ProfileSids = [profile.Sid],
        };
        var plan = new CleanupPlan
        {
            PlanId = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            CreatedBySid = env.ProcessUserSid,
            TargetUserSid = profile.Sid,
            Actions = [action],
        };

        _state.IsCleanupRunning = true;
        try
        {
            CleanupSession session = _sessions.Create(env, _shell.MainWindowHandle);
            _state.LastCleanup = await session.Runner.RunAsync(plan, session.Context, new Progress<ActionProgress>(_ => { }), CancellationToken.None);
        }
        finally
        {
            _state.IsCleanupRunning = false;
        }

        Refresh();
    }

    [RelayCommand]
    private async Task RescanAsync()
    {
        await _navigation.NavigateTo<ScanViewModel>();
    }

    /// <summary>Opens the helpdesk link. Shown only when the policy gives an https address (18.6).</summary>
    [RelayCommand]
    private void OpenHelpdesk()
    {
        if (ShowHelpdesk && _policy.HelpdeskUrl is { } url)
        {
            _shell.OpenUrl(url);
        }
    }

    /// <summary>Builds the report from the last scan, the findings of the last plan and the last cleanup (21.2).</summary>
    private ReportModel? BuildReport()
    {
        ScanResult? scan = _state.Scan;
        EnvironmentInfo? env = _state.Environment;
        if (scan is null || env is null)
        {
            return null;
        }

        return _reports.Build(scan, env, _state.ReportFindings ?? Array.Empty<Finding>(), _state.LastCleanup, DateTime.UtcNow);
    }

    /// <summary>Copies the ticket summary to the clipboard (UI thread, 21.2).</summary>
    [RelayCommand]
    private void CopySummary()
    {
        ReportModel? report = BuildReport();
        if (report is null)
        {
            _dialogs.ShowInfo("Scan your PC before you copy a summary.");
            return;
        }

        try
        {
            Clipboard.SetText(TicketSummaryWriter.ToText(report, _policy));
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            _log.Warning(ex, "The summary could not be copied to the clipboard.");
            _dialogs.ShowError("The summary could not be copied. Try again.");
        }
    }

    /// <summary>Saves the full report through ReportExporter (the .json or .html choice is made there).</summary>
    [RelayCommand]
    private void ExportReport()
    {
        ReportModel? report = BuildReport();
        if (report is null)
        {
            _dialogs.ShowInfo("Scan your PC before you export a report.");
            return;
        }

        _exporter.Export(report);
    }
}
