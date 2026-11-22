namespace StoragePilot.Core.Treemap;

/// <summary>Coefficients of the cushion surface. Value type: each child gets its own copy.</summary>
internal struct CushionSurface
{
    public double A; // x²
    public double B; // x
    public double C; // y²
    public double D; // y

    public void AddRidge(RectD r, double h)
    {
        if (r.Width > 0)
        {
            A -= 4 * h / r.Width;
            B += 4 * h * (r.Right + r.X) / r.Width;
        }

        if (r.Height > 0)
        {
            C -= 4 * h / r.Height;
            D += 4 * h * (r.Bottom + r.Y) / r.Height;
        }
    }
}
