using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Model;

namespace StoragePilot.App.Services;

/// <summary>The one selected node, shared by the tree, the treemap and the status bar (§18.4.1).</summary>
public sealed partial class SelectionService : ObservableObject
{
    [ObservableProperty] private NodeRef? _selected;  // the generated setter already ignores equal values (loop guard)
}
