using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;

namespace StoragePilot.App.Services;

/// <summary>Shared application state (§18.5). Findings and LastCleanup arrive in Phases 6 and 7.</summary>
public sealed partial class AppState : ObservableObject
{
    [ObservableProperty] private EnvironmentInfo? _environment;
    [ObservableProperty] private VolumeInfo? _volume;
    [ObservableProperty] private ScanResult? _scan;
    [ObservableProperty] private bool _isCleanupRunning;
}
