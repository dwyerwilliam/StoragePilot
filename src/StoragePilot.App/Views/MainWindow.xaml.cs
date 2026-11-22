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

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // A running cleanup keeps the window open until the current item ends (18.6).
        if (DataContext is MainViewModel closeGate && !closeGate.CanClose())
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
        if (e.Cancel)
        {
            return;
        }

        // Read RestoreBounds here, while the window still exists. After Closed it is always Rect.Empty.
        // It is the normal (not maximized) position and size; the view model still validates it.
        if (DataContext is MainViewModel viewModel)
        {
            Rect bounds = RestoreBounds;
            viewModel.SaveWindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                WindowState == WindowState.Maximized);
        }
    }
}
