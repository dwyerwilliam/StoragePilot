using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.Services;

/// <summary>Shared application state (§18.5).</summary>
public sealed partial class AppState : ObservableObject
{
    [ObservableProperty] private EnvironmentInfo? _environment;
    [ObservableProperty] private VolumeInfo? _volume;
    [ObservableProperty] private ScanResult? _scan;
    [ObservableProperty] private IReadOnlyList<Finding>? _findings;
    [ObservableProperty] private bool _isCleanupRunning;
    [ObservableProperty] private CleanupSessionResult? _lastCleanup;
    [ObservableProperty] private CleanupPlan? _pendingPlan; // set by Plan after Confirm; Progress takes it, then clears it

    /// <summary>The findings of the last cleanup's plan, kept for the Results export (18.5, 21.2). Progress sets it before it drops Findings.</summary>
    [ObservableProperty] private IReadOnlyList<Finding>? _reportFindings;

    /// <summary>Set by "Why is this here?" so the Plan opens that finding's details (§18.6).</summary>
    [ObservableProperty] private string? _focusRuleId;

    /// <summary>Set by "Show in Explore" so Explore zooms the treemap to that folder and selects the node (§18.6).</summary>
    [ObservableProperty] private NodeRef? _focusNode;

    /// <summary>The running session's stop request. Progress creates it; MainWindow.Closing and Stop cancel it.</summary>
    public CancellationTokenSource? CleanupStop { get; set; }
}
