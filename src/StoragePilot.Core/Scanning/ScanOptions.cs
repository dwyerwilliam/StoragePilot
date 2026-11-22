using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Scanning;

/// <summary>Inputs for one scan.</summary>
public sealed class ScanOptions
{
    public required string RootPath { get; init; }                  // PathUtil.SystemDriveRoot, e.g. "C:\"
    public required bool IsElevated { get; init; }
    public required IKnownPaths KnownPaths { get; init; }             // used to build ClassificationRules after enumeration
    public IReadOnlyList<string> OneDriveRoots { get; init; } = [];   // optional; OneDrive folders are also detected by name
    public int WorkerCount { get; init; } = Math.Clamp(Environment.ProcessorCount, 2, 8);
}
