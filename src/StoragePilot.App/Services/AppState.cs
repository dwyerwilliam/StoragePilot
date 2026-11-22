using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.Services;

/// <summary>Shared application state (§18.5). LastCleanup arrives in Phase 7.</summary>
public sealed partial class AppState : ObservableObject
{
    [ObservableProperty] private EnvironmentInfo? _environment;
    [ObservableProperty] private VolumeInfo? _volume;
    [ObservableProperty] private ScanResult? _scan;
    [ObservableProperty] private IReadOnlyList<Finding>? _findings;
    [ObservableProperty] private bool _isCleanupRunning;

    /// <summary>Set by "Why is this here?" so the Plan opens that finding's details (§18.6).</summary>
    [ObservableProperty] private string? _focusRuleId;

    /// <summary>Set by "Show in Explore" so Explore zooms the treemap to that folder and selects the node (§18.6).</summary>
    [ObservableProperty] private NodeRef? _focusNode;
}
