using CommunityToolkit.Mvvm.ComponentModel;

namespace StoragePilot.App.ViewModels;

/// <summary>Which notice a banner shows (§18.4). Report-only arrives in Phase 9.</summary>
public enum BannerKind
{
    OverTheShoulder,
    StaleScan,
    FsLogix,
    VirtualDesktop,
}

/// <summary>One notice shown above the page.</summary>
public sealed partial class BannerViewModel : ObservableObject
{
    public BannerViewModel(BannerKind kind, string text)
    {
        Kind = kind;
        Text = text;
    }

    public BannerKind Kind { get; }

    public string Text { get; }
}
