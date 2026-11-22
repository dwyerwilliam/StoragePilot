using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using StoragePilot.Core.Model;
using StoragePilot.Core.Treemap;

namespace StoragePilot.App.Converters;

/// <summary>Category to the same color the treemap uses for it (ColorPalette).</summary>
public sealed class CategoryToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        Category category = value is Category c ? c : Category.Other;
        uint rgb = ColorPalette.ForCategory(category);
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
