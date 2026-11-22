using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace StoragePilot.App.Converters;

/// <summary>Tree depth to a left margin of 16 DIP per level.</summary>
public sealed class DepthToIndentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int depth = value is int d ? d : 0;
        return new Thickness(depth * 16, 0, 0, 0);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
