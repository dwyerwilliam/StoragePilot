using System.Globalization;
using System.Windows.Data;

namespace StoragePilot.App.Converters;

/// <summary>Flips a boolean. Used where a visibility or enabled state is the opposite of a flag.</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return !(value is bool flag && flag);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return !(value is bool flag && flag);
    }
}
