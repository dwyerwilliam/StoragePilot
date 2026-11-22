using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public sealed class CategoryColorProvider : ITreemapColorProvider
{
    public CategoryColorProvider()
    {
    }

    public uint GetColor(NodeRef node) => node.Kind switch
    {
        NodeKind.Directory => ColorPalette.ForCategory(node.Directory!.Category),
        NodeKind.File => ColorPalette.ForCategory(node.GetFile().Category),
        _ => ColorPalette.Unaccounted, // pseudo nodes are colored by the layout engine, never here
    };
}
