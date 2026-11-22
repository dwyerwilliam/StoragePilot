using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>Results page (SCR-06): before and after space, one row per action, and the next-step cards.</summary>
public sealed partial class ResultsViewModel : ObservableObject, INavigationAware
{
    private const string RecycleBinRuleId = "user.recycle-bin";
    private const string NeedsAdministratorMessage = "Needs administrator.";

    private readonly AppState _state;
    private readonly NavigationService _navigation;
    private readonly DialogService _dialogs;
    private readonly ShellService _shell;
    private readonly CleanupSessionFactory _sessions;
    private readonly RuleCatalog _catalog;
    private readonly PolicySettings _policy;
    private readonly RecycleBin _recycleBin;
    private readonly ILogger _log;

    public ResultsViewModel(AppState state, NavigationService navigation, DialogService dialogs, ShellService shell,
                            CleanupSessionFactory sessions, RuleCatalog catalog, PolicySettings policy, RecycleBin recycleBin,
                            ILogger log)
    {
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
            ShowItHandoff = false;
            ShowHelpdesk = false;
            ShowEmptyRecycleBin = false;
            return;
        }

        long freed = last.MeasuredBytesFreed;
        HeadlineText = freed > 0 ? $"You freed {SizeFormatter.Format(freed)}." : "No space was freed.";
        TotalBytes = _state.Volume?.TotalBytes ?? 0;
        BeforeFreeBytes = last.FreeBytesBefore;
        AfterFreeBytes = last.FreeBytesAfter;

        foreach (ActionResult result in last.Results)
        {
            string title = _catalog.Find(result.RuleId)?.Title ?? result.RuleId;
            var row = new ActionRowViewModel(title);
            row.ApplyResult(result);
            Rows.Add(row);
        }

        // IT handoff: an action could not run for lack of administrator rights (18.6).
        ShowItHandoff = last.Results.Any(result => result.Outcome == ActionOutcome.NotRun && result.Message == NeedsAdministratorMessage);
        ItHandoffText = $"Some items need an administrator. Contact {_policy.HelpdeskName}.";
        ShowHelpdesk = Uri.TryCreate(_policy.HelpdeskUrl, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps;

        RefreshRecycleBin();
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
}
