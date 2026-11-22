using System.Globalization;
using StoragePilot.Core.Formatting;
using Xunit;

namespace StoragePilot.Core.Tests.Formatting;

public sealed class SizeFormatterTests
{
    [Fact]
    public void SizeFormatter_Formats()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            // §18.9: the decimal separator depends on the culture, so pin it for this test.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

            Assert.Equal("0 bytes", SizeFormatter.Format(0));
            Assert.Equal("512 bytes", SizeFormatter.Format(512));
            Assert.Equal("1.0 KB", SizeFormatter.Format(1024));
            Assert.Equal("1.5 KB", SizeFormatter.Format(1536));
            Assert.Equal("820 MB", SizeFormatter.Format(820L * 1024 * 1024));
            Assert.Equal("12.4 GB", SizeFormatter.Format((long)(12.4 * 1024L * 1024 * 1024)));
            Assert.Equal("128 GB", SizeFormatter.Format(128L * 1024 * 1024 * 1024));
            Assert.Equal("1.2 TB", SizeFormatter.Format((long)(1.2 * 1024L * 1024 * 1024 * 1024)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
