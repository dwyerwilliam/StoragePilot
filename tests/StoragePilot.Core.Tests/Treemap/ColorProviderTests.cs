using StoragePilot.Core.Model;
using StoragePilot.Core.Treemap;
using Xunit;

namespace StoragePilot.Core.Tests.Treemap;

public sealed class ColorProviderTests
{
    private static DirectoryNode BuildDirectory(Category category)
    {
        var dir = new DirectoryNode("Dir", null, 0, 0, 0, 0) { Category = category };
        dir.Files =
        [
            new FileRecord { Name = "a.dll", Logical = 1, Allocated = 1, ExtensionId = 1, Category = Category.Developer },
            new FileRecord { Name = "b.txt", Logical = 1, Allocated = 1, ExtensionId = 2, Category = Category.UserDocuments },
            new FileRecord { Name = "c.bin", Logical = 1, Allocated = 1, ExtensionId = 9, Category = Category.Other },
        ];
        return dir;
    }

    [Fact]
    public void ColorPalette_ForCategory_MatchesSpecTable()
    {
        Assert.Equal(0x4A78C2u, ColorPalette.ForCategory(Category.WindowsSystem));
        Assert.Equal(0xE07B39u, ColorPalette.ForCategory(Category.ManagedContent));
        Assert.Equal(0x6E7781u, ColorPalette.ForCategory(Category.SystemFiles));
        Assert.Equal(0x9AA0A6u, ColorPalette.ForCategory(Category.Other));
        Assert.Equal(0x9AA0A6u, ColorPalette.ForCategory((Category)200));
    }

    [Fact]
    public void ColorPalette_LegendLabels_MatchSpecTable()
    {
        Assert.Equal("Windows", ColorPalette.LegendLabel(Category.WindowsSystem));
        Assert.Equal("IT-managed content", ColorPalette.LegendLabel(Category.ManagedContent));
        Assert.Equal("Other", ColorPalette.LegendLabel(Category.Other));
    }

    [Fact]
    public void ColorPalette_FileTypes_HasTwelveColorsInSpecOrder()
    {
        Assert.Equal(12, ColorPalette.FileTypes.Count);
        Assert.Equal(0x4A78C2u, ColorPalette.FileTypes[0]);
        Assert.Equal(0x5B5FC7u, ColorPalette.FileTypes[11]);
    }

    [Fact]
    public void CategoryColorProvider_UsesCategoryOfDirectoryAndFile()
    {
        DirectoryNode dir = BuildDirectory(Category.CachesTemp);
        var provider = new CategoryColorProvider();

        Assert.Equal(ColorPalette.ForCategory(Category.CachesTemp), provider.GetColor(NodeRef.ForDirectory(dir)));
        Assert.Equal(ColorPalette.ForCategory(Category.Developer), provider.GetColor(NodeRef.ForFile(dir, 0)));
    }

    [Fact]
    public void ExtensionColorProvider_MapsTopExtensionsAndOthersToGray()
    {
        DirectoryNode dir = BuildDirectory(Category.Other);
        var stats = new List<ExtensionStat>
        {
            new(1, ".dll", 100, 1),
            new(2, ".txt", 50, 1),
        };
        var provider = new ExtensionColorProvider(stats);

        Assert.Equal(ColorPalette.FileTypes[0], provider.GetColor(NodeRef.ForFile(dir, 0)));
        Assert.Equal(ColorPalette.FileTypes[1], provider.GetColor(NodeRef.ForFile(dir, 1)));
        Assert.Equal(ColorPalette.OtherFileType, provider.GetColor(NodeRef.ForFile(dir, 2)));
        Assert.Equal(ColorPalette.OtherFileType, provider.GetColor(NodeRef.ForDirectory(dir)));
    }

    [Fact]
    public void HighlightColorProvider_KeepsMatchingFilesAndBlendsTheRest()
    {
        DirectoryNode dir = BuildDirectory(Category.Other);
        ITreemapColorProvider inner = new CategoryColorProvider();
        var provider = new HighlightColorProvider(inner, extensionId: 1);

        // Matching file keeps the inner color.
        Assert.Equal(inner.GetColor(NodeRef.ForFile(dir, 0)), provider.GetColor(NodeRef.ForFile(dir, 0)));

        // Non-matching file: c + (0x80 - c) * 0.7 per channel, rounded.
        uint expected = 0;
        uint innerColor = inner.GetColor(NodeRef.ForFile(dir, 1));
        foreach (int shift in new[] { 16, 8, 0 })
        {
            uint channel = (innerColor >> shift) & 0xFF;
            uint blended = (uint)Math.Round(channel + (0x80 - channel) * 0.7, MidpointRounding.AwayFromZero);
            expected |= blended << shift;
        }

        Assert.Equal(expected, provider.GetColor(NodeRef.ForFile(dir, 1)));
    }
}
