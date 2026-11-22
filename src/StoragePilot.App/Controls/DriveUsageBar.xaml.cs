using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using StoragePilot.Core.Formatting;

namespace StoragePilot.App.Controls;

/// <summary>Used, projected and free space as three proportional segments (§18.6).</summary>
public partial class DriveUsageBar : UserControl
{
    public static readonly DependencyProperty TotalBytesProperty =
        DependencyProperty.Register(nameof(TotalBytes), typeof(long), typeof(DriveUsageBar), new PropertyMetadata(0L, OnValueChanged));

    public static readonly DependencyProperty FreeBytesProperty =
        DependencyProperty.Register(nameof(FreeBytes), typeof(long), typeof(DriveUsageBar), new PropertyMetadata(0L, OnValueChanged));

    /// <summary>Optional. Free space after a planned cleanup, shown as a lighter segment.</summary>
    public static readonly DependencyProperty ProjectedFreeBytesProperty =
        DependencyProperty.Register(nameof(ProjectedFreeBytes), typeof(long), typeof(DriveUsageBar), new PropertyMetadata(0L, OnValueChanged));

    public DriveUsageBar()
    {
        InitializeComponent();
    }

    public long TotalBytes
    {
        get => (long)GetValue(TotalBytesProperty);
        set => SetValue(TotalBytesProperty, value);
    }

    public long FreeBytes
    {
        get => (long)GetValue(FreeBytesProperty);
        set => SetValue(FreeBytesProperty, value);
    }

    public long ProjectedFreeBytes
    {
        get => (long)GetValue(ProjectedFreeBytesProperty);
        set => SetValue(ProjectedFreeBytesProperty, value);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((DriveUsageBar)d).Refresh();
    }

    private void Refresh()
    {
        long total = Math.Max(0, TotalBytes);
        long free = Math.Clamp(FreeBytes, 0, total);
        long used = total - free;
        long gained = Math.Clamp(ProjectedFreeBytes - free, 0, used);
        long usedAfter = used - gained;

        UsedColumn.Width = new GridLength(usedAfter, GridUnitType.Star);
        AddedColumn.Width = new GridLength(gained, GridUnitType.Star);
        FreeColumn.Width = new GridLength(free, GridUnitType.Star);

        string caption = $"{SizeFormatter.Format(free)} free of {SizeFormatter.Format(total)}";
        if (gained > 0)
        {
            caption += $" (about {SizeFormatter.Format(gained)} more after cleanup)";
        }

        CaptionText.Text = caption;
        AutomationProperties.SetName(this, caption);
    }
}
