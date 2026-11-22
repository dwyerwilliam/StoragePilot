using System.Globalization;
using System.Windows.Data;
using StoragePilot.Core.Formatting;

namespace StoragePilot.App.Converters;

/// <summary>Byte count to "12.4 GB" (SizeFormatter).</summary>
public sealed class SizeToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is long bytes ? SizeFormatter.Format(bytes) : string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
