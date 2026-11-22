namespace StoragePilot.Core.Treemap;

/// <summary>Rendering parameters. Defaults are tuned for a WinDirStat-like look.</summary>
public sealed record TreemapOptions
{
    public double InitialHeight { get; init; } = 0.40;   // ridge height at depth 0
    public double HeightScale { get; init; } = 0.75;     // multiplier per level
    public double Ambient { get; init; } = 0.20;         // 0..1
    public double Brightness { get; init; } = 1.10;      // overall multiplier
    public double LightX { get; init; } = -0.0990147543; // normalize(-1, -1, 10): light from top-left
    public double LightY { get; init; } = -0.0990147543;
    public double LightZ { get; init; } = 0.9901475430;
    public double MinRecurseSidePx { get; init; } = 2.0; // stop descending below this rectangle side
    public int MaxDepth { get; init; } = 64;
    public bool ShowFreeSpace { get; init; }
    public bool ShowUnaccounted { get; init; }
    public uint BackgroundRgb { get; init; } = 0x202020;
    public uint FreeSpaceRgb { get; init; } = ColorPalette.FreeSpaceLight;   // the UI passes FreeSpaceDark in dark mode
}
