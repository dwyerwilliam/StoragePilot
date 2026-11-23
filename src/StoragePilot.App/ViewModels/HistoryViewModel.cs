using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Json;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>One row of the selected session's results (18.6, SCR-08).</summary>
public sealed record HistoryResultRow(string Title, string Outcome, string Freed, string Items, string Message);

/// <summary>One session in the History list (18.6, SCR-08).</summary>
public sealed class HistorySessionViewModel
{
    public HistorySessionViewModel(SessionSummaryRecord record)
    {
        Record = record;
        DateTime local = DateTime.SpecifyKind(record.StartedUtc, DateTimeKind.Utc).ToLocalTime();
        StartedText = local.ToString("g", CultureInfo.CurrentCulture);
        FreedText = SizeFormatter.Format(Math.Max(0, record.FreeBytesAfter - record.FreeBytesBefore));
        int cleaned = record.Results.Count(result => result.Outcome is ActionOutcome.Succeeded or ActionOutcome.PartiallySucceeded);
        SummaryText = $"{cleaned} cleaned, {record.Results.Count - cleaned} skipped or not run";
        ElevatedText = record.Elevated ? "Ran as administrator" : "Ran as a standard user";
    }

    public SessionSummaryRecord Record { get; }

    public string StartedText { get; }

    public string FreedText { get; }

    public string SummaryText { get; }

    public string ElevatedText { get; }
}

/// <summary>History page (SCR-08): past cleanup sessions from the user audit folder, newest first.</summary>
public sealed partial class HistoryViewModel : ObservableObject, INavigationAware
{
    private readonly AuditLog _audit;
    private readonly RuleCatalog _catalog;
    private readonly DialogService _dialogs;
    private readonly ShellService _shell;
    private readonly ILogger _log;

    public HistoryViewModel(AuditLog audit, RuleCatalog catalog, DialogService dialogs, ShellService shell, ILogger log)
    {
        _audit = audit;
        _catalog = catalog;
        _dialogs = dialogs;
        _shell = shell;
        _log = log;
    }

    public ObservableCollection<HistorySessionViewModel> Sessions { get; } = new();

    public ObservableCollection<HistoryResultRow> SelectedResults { get; } = new();

    [ObservableProperty] private HistorySessionViewModel? _selectedSession;

    [ObservableProperty] private bool _hasSessions;

    public bool HasNoSessions => !HasSessions;

    partial void OnHasSessionsChanged(bool value) => OnPropertyChanged(nameof(HasNoSessions));

    public string EmptyText => "No cleanups yet. Results appear here after you clean.";

    public Task OnNavigatedToAsync()
    {
        Reload();
        return Task.CompletedTask;
    }

    partial void OnSelectedSessionChanged(HistorySessionViewModel? value) => ShowResults(value);

    /// <summary>Reads the sessions on every visit. The newest session is selected.</summary>
    private void Reload()
    {
        Sessions.Clear();
        try
        {
            foreach (SessionSummaryRecord record in _audit.ReadSessions().OrderByDescending(record => record.StartedUtc))
            {
                Sessions.Add(new HistorySessionViewModel(record));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "The cleanup history could not be read.");
        }

        HasSessions = Sessions.Count > 0;
        SelectedSession = Sessions.FirstOrDefault();
        ShowResults(SelectedSession);
    }

    private void ShowResults(HistorySessionViewModel? session)
    {
        SelectedResults.Clear();
        if (session is null)
        {
            return;
        }

        foreach (ActionResult result in session.Record.Results)
        {
            string title = _catalog.Find(result.RuleId)?.Title ?? result.RuleId;
            SelectedResults.Add(new HistoryResultRow(
                title,
                result.Outcome.ToString(),
                SizeFormatter.Format(result.BytesFreed),
                $"{result.ItemsDone} done, {result.ItemsSkipped} skipped",
                result.Message ?? string.Empty));
        }
    }

    /// <summary>Saves the selected session record as JSON.</summary>
    [RelayCommand]
    private void ExportSession()
    {
        if (SelectedSession is null)
        {
            return;
        }

        string? path = _dialogs.AskSavePath($"session-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json", "JSON (*.json)|*.json");
        if (path is null)
        {
            return;
        }

        string json = JsonSerializer.Serialize(SelectedSession.Record, StoragePilotJsonContext.Default.SessionSummaryRecord);
        try
        {
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(ex, "The session could not be exported to {Path}", path);
            _dialogs.ShowError("The session could not be saved. Choose another location.");
        }
    }

    [RelayCommand]
    private void OpenLogFolder() => _shell.OpenFolder(AppPaths.UserLogs);
}
