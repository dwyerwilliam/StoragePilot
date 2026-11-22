using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public sealed class HighlightColorProvider : ITreemapColorProvider
{
    private const uint GrayRgb = 0x808080;
    private const double BlendToGray = 0.7;

    private readonly ITreemapColorProvider _inner;
    private readonly ushort _extensionId;

    public HighlightColorProvider(ITreemapColorProvider inner, ushort extensionId)
    {
        _inner = inner;
        _extensionId = extensionId;
    }

    public uint GetColor(NodeRef node)
    {
        uint color = _inner.GetColor(node);
        if (node.IsFile && node.GetFile().ExtensionId == _extensionId)
        {
            return color;
        }

        // Everything else is blended 70% toward gray, per channel.
        uint r = BlendChannel((color >> 16) & 0xFF, (GrayRgb >> 16) & 0xFF);
        uint g = BlendChannel((color >> 8) & 0xFF, (GrayRgb >> 8) & 0xFF);
        uint b = BlendChannel(color & 0xFF, GrayRgb & 0xFF);
        return (r << 16) | (g << 8) | b;
    }

    private static uint BlendChannel(uint channel, uint gray)
    {
        double value = channel + (gray - channel) * BlendToGray;
        return (uint)Math.Round(value, MidpointRounding.AwayFromZero);
    }
}
