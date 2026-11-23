using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;

namespace StoragePilot.App.ViewModels;

/// <summary>One action row on the Progress and Results pages (TECHNICAL_SPEC 18.6).</summary>
public sealed partial class ActionRowViewModel : ObservableObject
{
    [ObservableProperty] private string _status = "Waiting";
    [ObservableProperty] private string _freedText = "0 bytes";
    [ObservableProperty] private string _itemsText = string.Empty;
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private string _skipText = string.Empty;

    public ActionRowViewModel(string title)
    {
        Title = title;
    }

    public string Title { get; }

    /// <summary>Live numbers while the action runs.</summary>
    public void ApplyProgress(ActionProgress progress)
    {
        Status = "Working";
        ItemsText = $"{progress.ItemsDone:N0} items";
        FreedText = SizeFormatter.Format(progress.BytesFreed);
    }

    /// <summary>Final numbers once the action has finished.</summary>
    public void ApplyResult(ActionResult result)
    {
        Status = StatusText(result.Outcome);
        FreedText = SizeFormatter.Format(result.BytesFreed);
        ItemsText = result.ItemsDone > 0 || result.ItemsSkipped > 0
            ? $"{result.ItemsDone:N0} removed, {result.ItemsSkipped:N0} skipped"
            : string.Empty;
        SkipText = result.SkipCounts.Count == 0
            ? string.Empty
            : "Skipped: " + string.Join(", ", result.SkipCounts.Select(pair => $"{pair.Value:N0} {SkipReasonText(pair.Key)}"));
        Message = result.Message ?? string.Empty;
    }

    /// <summary>The skip reason in words for users (FR-CLN-10). Never show the enum name.</summary>
    public static string SkipReasonText(SkipReason reason) => reason switch
    {
        SkipReason.InUse => "in use",
        SkipReason.AccessDenied => "access denied",
        SkipReason.ChangedSinceScan => "changed since scan",
        SkipReason.Protected => "protected",
        SkipReason.NotFound => "already gone",
        SkipReason.PathTooLong => "path too long",
        SkipReason.CancelledByUser => "stopped",
        SkipReason.Other => "other",
        _ => "other",
    };

    public static string StatusText(ActionOutcome outcome) => outcome switch
    {
        ActionOutcome.Succeeded => "Done",
        ActionOutcome.PartiallySucceeded => "Done, some items skipped",
        ActionOutcome.Failed => "Failed",
        ActionOutcome.Blocked => "Blocked",
        ActionOutcome.NotRun => "Not run",
        ActionOutcome.Cancelled => "Stopped",
        _ => "Nothing to do",
    };
}
