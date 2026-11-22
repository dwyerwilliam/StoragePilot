using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Model;

namespace StoragePilot.App.ViewModels;

/// <summary>Icon shown in a tree row. Aggregate is the "N more files" row, and the search info row.</summary>
public enum TreeRowIcon { Folder, File, Locked, Link, Cloud, Aggregate }

/// <summary>One visible row of the flattened tree (§18.6, Explore).</summary>
public sealed partial class TreeRowViewModel : ObservableObject
{
    [ObservableProperty] private bool _isExpanded;

    public required NodeRef Node { get; init; }
    public required int Depth { get; init; }
    public bool HasChildren { get; init; }
    public required string Name { get; init; }
    public long SizeOnDisk { get; init; }
    public long Size { get; init; }
    public double PercentOfParent { get; init; }      // 0..1
    public long Items { get; init; }
    public long Files { get; init; }
    public DateTime? LastModifiedLocal { get; init; }
    public Category Category { get; init; }
    public string CategoryText { get; init; } = "";
    public string? RuleBadge { get; set; }            // "Cleanable: …" or "Explains: …" (§18.6)
    public TreeRowIcon Icon { get; init; }
}
