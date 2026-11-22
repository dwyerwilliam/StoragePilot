using StoragePilot.Core.Rules;

namespace StoragePilot.App.Services;

/// <summary>Theme choice in Settings. Stored in settings.json (§18.6).</summary>
public enum ThemeChoice { System, Light, Dark }

/// <summary>Last window position and size, restored at startup (§18.2 step 4).</summary>
public sealed record WindowPlacementSettings(double Left, double Top, double Width, double Height, bool IsMaximized)
{
    /// <summary>True only for finite values with a positive size. Rect.Empty has infinite values and must not be saved (§18.6).</summary>
    public static bool IsUsable(double left, double top, double width, double height)
    {
        return double.IsFinite(left) && double.IsFinite(top) && double.IsFinite(width) && double.IsFinite(height)
               && width > 0 && height > 0;
    }
}

/// <summary>User preferences (§18.6).</summary>
public sealed record UserSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public DeleteMode PersonalFilesMode { get; init; } = DeleteMode.RecycleBin;   // Permanent only when the user chooses it
    public Dictionary<string, int> MinAgeOverrides { get; init; } = new(); // ruleId → days (raise-only, §18.6.1)
    public long LargeFileThresholdBytes { get; init; } = 1L << 30;         // 100 MB .. 10 GB
    public List<string> Exclusions { get; init; } = new();
    public bool ShowNothingFound { get; init; }
    public WindowPlacementSettings? Window { get; init; }
}
