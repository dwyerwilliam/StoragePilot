namespace StoragePilot.Core.Treemap;

internal static class CushionRenderer
{
    /// <summary>Shades every pixel whose CENTER lies inside r. Pixels are 0xFFRRGGBB ints (Bgr32 in memory).</summary>
    public static void RenderLeaf(int[] pixels, int width, int height, RectD r, in CushionSurface s,
                                  uint baseRgb, TreemapOptions o)
    {
        GetPixelRange(width, height, r, out int x0, out int x1, out int y0, out int y1);
        if (x0 >= x1 || y0 >= y1) return;

        double baseR = (baseRgb >> 16) & 0xFF, baseG = (baseRgb >> 8) & 0xFF, baseB = baseRgb & 0xFF;
        for (int iy = y0; iy < y1; iy++)
        {
            double py = iy + 0.5;
            double ny = -(2 * s.C * py + s.D);
            int row = iy * width;
            for (int ix = x0; ix < x1; ix++)
            {
                double px = ix + 0.5;
                double nx = -(2 * s.A * px + s.B);
                double cos = (nx * o.LightX + ny * o.LightY + o.LightZ) / Math.Sqrt(nx * nx + ny * ny + 1.0);
                if (cos < 0) cos = 0;
                double f = (o.Ambient + (1 - o.Ambient) * cos) * o.Brightness;
                uint red = ClampByte(baseR * f), green = ClampByte(baseG * f), blue = ClampByte(baseB * f);
                pixels[row + ix] = unchecked((int)(0xFF000000u | (red << 16) | (green << 8) | blue));
            }
        }
    }

    /// <summary>Flat fill (free space / unknown space blocks).</summary>
    public static void RenderFlat(int[] pixels, int width, int height, RectD r, uint rgb)
    {
        GetPixelRange(width, height, r, out int x0, out int x1, out int y0, out int y1);
        if (x0 >= x1 || y0 >= y1) return;

        int color = unchecked((int)(0xFF000000u | (rgb & 0xFFFFFF)));
        for (int iy = y0; iy < y1; iy++)
        {
            int row = iy * width;
            for (int ix = x0; ix < x1; ix++)
            {
                pixels[row + ix] = color;
            }
        }
    }

    /// <summary>Pixel index range [x0, x1) × [y0, y1) whose centers lie inside r (half-open, clipped to the bitmap).</summary>
    private static void GetPixelRange(int width, int height, RectD r, out int x0, out int x1, out int y0, out int y1)
    {
        x0 = Math.Max(0, (int)Math.Ceiling(r.X - 0.5));
        x1 = Math.Min(width, (int)Math.Ceiling(r.Right - 0.5));   // exclusive
        y0 = Math.Max(0, (int)Math.Ceiling(r.Y - 0.5));
        y1 = Math.Min(height, (int)Math.Ceiling(r.Bottom - 0.5)); // exclusive
    }

    private static uint ClampByte(double v) => v <= 0 ? 0u : v >= 255 ? 255u : (uint)v;
}
