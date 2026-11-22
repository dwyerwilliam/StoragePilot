using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public interface ITreemapColorProvider
{
    uint GetColor(NodeRef node); // 0x00RRGGBB
}
