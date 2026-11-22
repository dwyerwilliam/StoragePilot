using StoragePilot.Core.Formatting;
using Xunit;

namespace StoragePilot.Core.Tests.Formatting;

public sealed class TextShortenerTests
{
    [Fact]
    public void TextShortener_MiddleEllipsis()
    {
        // Short text is returned unchanged.
        Assert.Equal("C:\\Temp", TextShortener.MiddleEllipsis("C:\\Temp", 80));

        // A 100-character text becomes exactly 80 characters: the start, one ellipsis, and the end.
        string text = new string('S', 50) + new string('E', 50);
        string shortened = TextShortener.MiddleEllipsis(text, 80);

        Assert.Equal(80, shortened.Length);
        Assert.StartsWith(text.Substring(0, 39), shortened, StringComparison.Ordinal);
        Assert.EndsWith(text.Substring(text.Length - 40), shortened, StringComparison.Ordinal);
        Assert.Equal(1, shortened.Count(c => c == '…'));
    }
}
