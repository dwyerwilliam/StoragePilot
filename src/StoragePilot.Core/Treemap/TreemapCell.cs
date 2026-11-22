using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public readonly record struct TreemapCell(RectD Rect, NodeRef Node, int Depth, int ParentIndex);
