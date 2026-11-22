using System.Windows;
using StoragePilot.App.ViewModels;

namespace StoragePilot.App.Views;

/// <summary>Main window. Pure view glue: it remembers the window placement when it closes.</summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        // RestoreBounds is the normal (not maximized) position and size. It can be Rect.Empty, so the view model validates it.
        if (DataContext is MainViewModel viewModel)
        {
            Rect bounds = RestoreBounds;
            viewModel.SaveWindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                WindowState == WindowState.Maximized);
        }
    }
}
