using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public sealed class TreemapResult
{
    private Dictionary<NodeRef, int>? _cellIndex;

    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int[] Pixels { get; init; }
    public required IReadOnlyList<TreemapCell> Cells { get; init; }

    /// <summary>Deepest cell containing the pixel point, or -1. Cells are in pre-order, so scan BACKWARD.</summary>
    public int HitTest(double px, double py)
    {
        for (int i = Cells.Count - 1; i >= 0; i--)
        {
            if (Cells[i].Rect.Contains(px, py)) return i;
        }

        return -1;
    }

    /// <summary>Index of the cell for node, or -1. Builds a Dictionary on first use.</summary>
    public int FindCell(NodeRef node)
    {
        if (_cellIndex is null)
        {
            var index = new Dictionary<NodeRef, int>(Cells.Count);
            for (int i = 0; i < Cells.Count; i++)
            {
                index.TryAdd(Cells[i].Node, i);
            }

            _cellIndex = index;
        }

        return _cellIndex.TryGetValue(node, out int found) ? found : -1;
    }
}
