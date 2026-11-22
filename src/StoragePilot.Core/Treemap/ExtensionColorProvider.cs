using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public sealed class ExtensionColorProvider : ITreemapColorProvider
{
    private readonly Dictionary<ushort, uint> _colors = new();

    /// <param name="stats">Extension totals, largest first. The first 12 map to <see cref="ColorPalette.FileTypes"/>.</param>
    public ExtensionColorProvider(IReadOnlyList<ExtensionStat> stats)
    {
        int count = Math.Min(stats.Count, ColorPalette.FileTypes.Count);
        for (int i = 0; i < count; i++)
        {
            _colors.TryAdd(stats[i].Id, ColorPalette.FileTypes[i]);
        }
    }

    public uint GetColor(NodeRef node)
    {
        if (!node.IsFile)
        {
            return ColorPalette.OtherFileType;
        }

        ushort extensionId = node.GetFile().ExtensionId;
        return _colors.TryGetValue(extensionId, out uint color) ? color : ColorPalette.OtherFileType;
    }
}
