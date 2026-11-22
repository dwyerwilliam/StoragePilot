using StoragePilot.Core.Treemap;
using Xunit;

namespace StoragePilot.Core.Tests.Treemap;

public sealed class CushionRendererTests
{
    private const int Size = 100;

    private static int[] RenderSingleCushion()
    {
        var rect = new RectD(0, 0, Size, Size);
        var surface = new CushionSurface();
        surface.AddRidge(rect, new TreemapOptions().InitialHeight);

        var pixels = new int[Size * Size];
        CushionRenderer.RenderLeaf(pixels, Size, Size, rect, surface, 0x808080, new TreemapOptions());
        return pixels;
    }

    private static double Brightness(int pixel)
    {
        int r = (pixel >> 16) & 0xFF, g = (pixel >> 8) & 0xFF, b = pixel & 0xFF;
        return (r + g + b) / 3.0;
    }

    private static double AverageBrightness(int[] pixels, int x0, int x1, int y0, int y1)
    {
        double sum = 0;
        int count = 0;
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                sum += Brightness(pixels[y * Size + x]);
                count++;
            }
        }

        return sum / count;
    }

    [Fact]
    public void CushionRenderer_TopLeftQuadrantIsBrighterThanBottomRight()
    {
        int[] pixels = RenderSingleCushion();

        double topLeft = AverageBrightness(pixels, 0, Size / 2, 0, Size / 2);
        double bottomRight = AverageBrightness(pixels, Size / 2, Size, Size / 2, Size);

        Assert.True(topLeft > bottomRight, $"Top-left {topLeft} should be brighter than bottom-right {bottomRight}.");
    }

    [Fact]
    public void CushionRenderer_CenterIsBrighterThanCorners()
    {
        int[] pixels = RenderSingleCushion();

        double center = Brightness(pixels[(Size / 2) * Size + Size / 2]);
        double[] corners =
        [
            Brightness(pixels[0]),
            Brightness(pixels[Size - 1]),
            Brightness(pixels[(Size - 1) * Size]),
            Brightness(pixels[Size * Size - 1]),
        ];

        foreach (double corner in corners)
        {
            Assert.True(center > corner, $"Center {center} should be brighter than corner {corner}.");
        }
    }

    [Fact]
    public void CushionRenderer_FractionalSharedEdgeIsPaintedExactlyOnce()
    {
        // Left rectangle ends at x = 10.3; right rectangle starts there. Pixel 10 (center 10.5) belongs to the right one.
        const int width = 20;
        const int height = 1;
        var left = new RectD(0, 0, 10.3, 1);
        var right = new RectD(10.3, 0, 10, 1);

        var leftPixels = new int[width * height];
        var rightPixels = new int[width * height];
        CushionRenderer.RenderFlat(leftPixels, width, height, left, 0x111111);
        CushionRenderer.RenderFlat(rightPixels, width, height, right, 0x222222);

        for (int x = 0; x < width; x++)
        {
            bool painted1 = leftPixels[x] != 0;
            bool painted2 = rightPixels[x] != 0;
            Assert.True(painted1 ^ painted2, $"Pixel {x} was painted {(painted1 ? 1 : 0) + (painted2 ? 1 : 0)} times.");
        }

        Assert.Equal(0, leftPixels[10]);
        Assert.NotEqual(0, rightPixels[10]);
        Assert.NotEqual(0, leftPixels[9]);
    }

    [Fact]
    public void CushionRenderer_LeafFractionalSharedEdgeIsPaintedExactlyOnce()
    {
        const int width = 20;
        const int height = 1;
        var left = new RectD(0, 0, 10.3, 1);
        var right = new RectD(10.3, 0, 10, 1);
        var surface = new CushionSurface();
        var options = new TreemapOptions();

        var leftPixels = new int[width * height];
        var rightPixels = new int[width * height];
        CushionRenderer.RenderLeaf(leftPixels, width, height, left, surface, 0x808080, options);
        CushionRenderer.RenderLeaf(rightPixels, width, height, right, surface, 0x808080, options);

        for (int x = 0; x < width; x++)
        {
            bool painted1 = leftPixels[x] != 0;
            bool painted2 = rightPixels[x] != 0;
            Assert.True(painted1 ^ painted2, $"Pixel {x} was painted {(painted1 ? 1 : 0) + (painted2 ? 1 : 0)} times.");
        }
    }
}
