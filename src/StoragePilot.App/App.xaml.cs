using Serilog;
using StoragePilot.App.Views;
using System.Windows;
using System.Windows.Threading;

namespace StoragePilot.App;

/// <summary>Application entry. Phase 0: error hooks, theme, and the empty main window (§18.2).</summary>
public partial class App : Application
{
    private const string FriendlyMessage = "Storage Pilot hit an unexpected problem. Details are in the log file.";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // §18.2 step 1: unhandled exceptions are logged and shown as a friendly message.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "Unhandled exception in AppDomain");
        };

        // §18.7: follow the Windows light/dark setting. Do not set ThemeMode in high contrast.
        if (!SystemParameters.HighContrast)
        {
            ThemeMode = ThemeMode.System;
        }

        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Fatal(e.Exception, "Unhandled UI exception");
        MessageBox.Show(FriendlyMessage, "Storage Pilot");
        e.Handled = true;
    }
}
