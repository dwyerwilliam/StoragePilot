namespace StoragePilot.Core.Treemap;

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double Area => Width * Height;

    /// <summary>Half-open containment: [X, Right) × [Y, Bottom). Adjacent rectangles never both contain a point.</summary>
    public bool Contains(double px, double py) => px >= X && px < Right && py >= Y && py < Bottom;
}
