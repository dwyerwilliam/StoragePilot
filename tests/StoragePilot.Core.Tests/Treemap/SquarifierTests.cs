using StoragePilot.Core.Treemap;
using Xunit;

namespace StoragePilot.Core.Tests.Treemap;

public sealed class SquarifierTests
{
    private static readonly double[] Sizes = [600, 300, 250, 120, 80, 40, 20, 10, 5, 1];

    [Fact]
    public void Squarifier_AreasAreProportionalToSizes()
    {
        var bounds = new RectD(0, 0, 800, 500);
        var output = new RectD[Sizes.Length];
        Squarifier.Layout(Sizes, bounds, output);

        double total = Sizes.Sum();
        for (int i = 0; i < Sizes.Length; i++)
        {
            double expected = bounds.Area * Sizes[i] / total;
            Assert.True(Math.Abs(output[i].Area - expected) <= expected * 0.005,
                $"Item {i}: area {output[i].Area} differs from expected {expected} by more than 0.5%.");
        }
    }

    [Fact]
    public void Squarifier_RectanglesDoNotOverlap()
    {
        var bounds = new RectD(0, 0, 800, 500);
        var output = new RectD[Sizes.Length];
        Squarifier.Layout(Sizes, bounds, output);

        for (int i = 0; i < output.Length; i++)
        {
            for (int j = i + 1; j < output.Length; j++)
            {
                double overlapWidth = Math.Min(output[i].Right, output[j].Right) - Math.Max(output[i].X, output[j].X);
                double overlapHeight = Math.Min(output[i].Bottom, output[j].Bottom) - Math.Max(output[i].Y, output[j].Y);
                double overlap = Math.Max(0, overlapWidth) * Math.Max(0, overlapHeight);
                Assert.True(overlap < 1e-6, $"Items {i} and {j} overlap by {overlap}.");
            }
        }
    }

    [Fact]
    public void Squarifier_UnionOfAreasEqualsBounds()
    {
        var bounds = new RectD(10, 20, 640, 480);
        var output = new RectD[Sizes.Length];
        Squarifier.Layout(Sizes, bounds, output);

        double sum = output.Sum(r => r.Area);
        Assert.True(Math.Abs(sum - bounds.Area) < 1e-6 * bounds.Area, $"Sum of areas {sum} differs from bounds {bounds.Area}.");

        foreach (RectD r in output)
        {
            Assert.True(r.X >= bounds.X - 1e-9 && r.Right <= bounds.Right + 1e-9);
            Assert.True(r.Y >= bounds.Y - 1e-9 && r.Bottom <= bounds.Bottom + 1e-9);
        }
    }

    [Fact]
    public void Squarifier_SingleItemFillsBounds()
    {
        var bounds = new RectD(5, 7, 123, 45);
        var output = new RectD[1];
        Squarifier.Layout([42.0], bounds, output);

        Assert.Equal(bounds, output[0]);
    }
}
