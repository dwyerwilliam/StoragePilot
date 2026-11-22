using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace StoragePilot.App.Views;

/// <summary>Plan page (SCR-03). Bindings live in PlanView.xaml and PlanViewModel. The code here only resizes the
/// details panel.</summary>
public partial class PlanView : UserControl
{
    private const double MinDetailsWidth = 360;
    private const double MinListWidth = 360;

    public PlanView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => DetailsPanel.Width = ClampDetailsWidth(DetailsPanel.Width);
    }

    /// <summary>The grip sits on the panel's left edge, so dragging left (a negative change) widens the panel.</summary>
    private void OnDetailsResizeDelta(object sender, DragDeltaEventArgs e)
    {
        DetailsPanel.Width = ClampDetailsWidth(DetailsPanel.Width - e.HorizontalChange);
    }

    /// <summary>Keeps the panel at least MinDetailsWidth wide and leaves the findings list at least MinListWidth.</summary>
    private double ClampDetailsWidth(double width)
    {
        double max = Math.Max(MinDetailsWidth, ActualWidth - MinListWidth);
        return Math.Clamp(width, MinDetailsWidth, max);
    }
}
