using StoragePilot.Core.Model;
using Xunit;

namespace StoragePilot.Core.Tests.Model;

public sealed class ExtensionTableTests
{
    [Theory]
    [InlineData("file.DLL", ".dll")]
    [InlineData("archive.tar.GZ", ".gz")]
    [InlineData("a.abcdefghijklmno", ".abcdefghijklmno")] // 15 letters: 16 characters with the dot, allowed
    public void ExtensionTable_GetExtensionKey_LowersAndKeepsShortExtensions(string fileName, string expected)
    {
        Assert.Equal(expected, ExtensionTable.GetExtensionKey(fileName));
    }

    [Theory]
    [InlineData(".gitignore")]
    [InlineData("file.")]
    [InlineData("README")]
    [InlineData("a.abcdefghijklmnopq")] // 17 letters: 18 characters with the dot, too long
    public void ExtensionTable_GetExtensionKey_ReturnsEmptyWhenNoUsableExtension(string fileName)
    {
        Assert.Equal(string.Empty, ExtensionTable.GetExtensionKey(fileName));
    }

    [Fact]
    public void ExtensionTable_GetOrAddForFileName_ReusesIdsCaseInsensitively()
    {
        var table = new ExtensionTable();

        ushort first = table.GetOrAddForFileName("one.DLL");
        ushort second = table.GetOrAddForFileName("two.dll");

        Assert.Equal(first, second);
        Assert.Equal(".dll", table.GetName(first));
        Assert.Equal(ExtensionTable.NoExtensionId, table.GetOrAddForFileName(".gitignore"));
    }
}
