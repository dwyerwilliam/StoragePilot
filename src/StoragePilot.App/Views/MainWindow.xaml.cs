using System.Diagnostics;
using System.Windows;
using Serilog;
using StoragePilot.App.ViewModels;

namespace StoragePilot.App.Views;

/// <summary>Main window. Pure view glue: it remembers the window placement when it closes.</summary>
public partial class MainWindow : Window
{
    private bool _firstRenderLogged;

    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>Logs the startup time once, at the first ContentRendered (§22.6).</summary>
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_firstRenderLogged)
        {
            return;
        }

        _firstRenderLogged = true;
        using Process self = Process.GetCurrentProcess();
        double ms = (DateTime.UtcNow - self.StartTime.ToUniversalTime()).TotalMilliseconds;
        Log.Information("Home shown {Ms:F0} ms after the process started", ms);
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
