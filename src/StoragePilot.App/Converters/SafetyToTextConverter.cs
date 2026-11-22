using System.Globalization;
using System.Windows.Data;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.Converters;

/// <summary>Safety level to the label shown on a chip.</summary>
public sealed class SafetyToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        SafetyLevel.Safe => "Safe",
        SafetyLevel.Review => "Review",
        SafetyLevel.Advanced => "Advanced",
        SafetyLevel.InfoOnly => "For information",
        _ => string.Empty,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
