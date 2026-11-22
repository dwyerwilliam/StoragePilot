namespace StoragePilot.Core.Treemap;

internal static class Squarifier
{
    /// <param name="sizes">Strictly positive values sorted in DESCENDING order.</param>
    /// <param name="bounds">Rectangle to fill.</param>
    /// <param name="output">Receives one rectangle per size, same order. Must have sizes.Length elements.</param>
    public static void Layout(ReadOnlySpan<double> sizes, RectD bounds, Span<RectD> output)
    {
        if (sizes.Length == 0) return;

        double total = 0;
        foreach (double s in sizes) total += s;
        if (total <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            output.Fill(new RectD(bounds.X, bounds.Y, 0, 0));
            return;
        }

        double scale = bounds.Width * bounds.Height / total;   // pixel area per size unit
        RectD free = bounds;
        int start = 0;
        while (start < sizes.Length)
        {
            double shortSide = Math.Min(free.Width, free.Height);
            int end = start;
            double rowArea = 0;
            double worst = double.PositiveInfinity;
            while (end < sizes.Length)
            {
                double candidateArea = rowArea + sizes[end] * scale;
                double candidateWorst = WorstAspect(sizes[start] * scale, sizes[end] * scale, candidateArea, shortSide);
                if (end > start && candidateWorst > worst)
                {
                    break; // adding this item would make the row less square
                }

                worst = candidateWorst;
                rowArea = candidateArea;
                end++;
            }

            free = LayoutRow(sizes, start, end, rowArea, scale, free, output);
            start = end;
        }
    }

    /// <summary>Worst aspect ratio in a row. maxArea = first item, minArea = last item (input is sorted descending).</summary>
    private static double WorstAspect(double maxArea, double minArea, double rowArea, double side)
    {
        double side2 = side * side;
        double row2 = rowArea * rowArea;
        return Math.Max(side2 * maxArea / row2, row2 / (side2 * minArea));
    }

    private static RectD LayoutRow(ReadOnlySpan<double> sizes, int start, int end, double rowArea,
                                   double scale, RectD free, Span<RectD> output)
    {
        if (free.Width >= free.Height)
        {
            // Wide space: the row is a vertical column on the left.
            double thickness = rowArea / free.Height;
            double y = free.Y;
            for (int i = start; i < end; i++)
            {
                double h = i == end - 1 ? free.Bottom - y : sizes[i] * scale / thickness; // last item absorbs rounding
                output[i] = new RectD(free.X, y, thickness, h);
                y += h;
            }

            return new RectD(free.X + thickness, free.Y, Math.Max(0, free.Width - thickness), free.Height);
        }
        else
        {
            // Tall space: the row is a horizontal strip at the top.
            double thickness = rowArea / free.Width;
            double x = free.X;
            for (int i = start; i < end; i++)
            {
                double w = i == end - 1 ? free.Right - x : sizes[i] * scale / thickness;
                output[i] = new RectD(x, free.Y, w, thickness);
                x += w;
            }

            return new RectD(free.X, free.Y + thickness, free.Width, Math.Max(0, free.Height - thickness));
        }
    }
}
