using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.Converters;

/// <summary>Safety level to the theme brush for its chip (Resources/Theme.xaml).</summary>
public sealed class SafetyToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = value switch
        {
            SafetyLevel.Safe => "SP.SafeBrush",
            SafetyLevel.Review => "SP.ReviewBrush",
            SafetyLevel.Advanced => "SP.AdvancedBrush",
            _ => "SP.InfoBrush",
        };
        return Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
