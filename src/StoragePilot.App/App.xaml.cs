using Microsoft.Extensions.DependencyInjection;
using Serilog;
using StoragePilot.App.Composition;
using StoragePilot.App.Services;
using StoragePilot.App.ViewModels;
using StoragePilot.App.Views;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using System.Windows;
using System.Windows.Threading;

namespace StoragePilot.App;

/// <summary>Application entry. Builds DI, shows the main window, and starts detection (§18.2).</summary>
public partial class App : Application
{
    private const string FriendlyMessage = "Storage Pilot hit an unexpected problem. Details are in the log file.";

    /// <summary>The DI container (§18.3). Set in OnStartup.</summary>
    public IServiceProvider Container { get; private set; } = default!;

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

        // §18.2 step 2: the service provider (§18.3).
        var services = new ServiceCollection();
        ServiceRegistration.Register(services);
        Container = services.BuildServiceProvider();

        // §18.2 step 2: load the settings once, then apply the theme.
        UserSettings settings = Container.GetRequiredService<SettingsService>().Load();
        Container.GetRequiredService<ThemeService>().Apply(settings);

        // §18.2 step 3: load and validate the rule catalog. A broken catalog is a release blocker (§12.3).
        try
        {
            _ = Container.GetRequiredService<RuleCatalog>();
        }
        catch (RuleCatalogException ex)
        {
            Log.Fatal(ex, "The rule catalog is invalid: {Errors}", string.Join("; ", ex.Errors));
            MessageBox.Show("Storage Pilot's rule catalog is damaged, so the app cannot start. Reinstall Storage Pilot. Details are in the log file.",
                "Storage Pilot", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // §18.2 step 4: the main window with its view model.
        var mainViewModel = Container.GetRequiredService<MainViewModel>();
        var window = new MainWindow { DataContext = mainViewModel };
        RestorePlacement(window, settings.Window);
        window.Show();
        _ = mainViewModel.StartAsync();

        // §18.2 step 5: detection runs in the background; Home shows "Checking this PC…" until it completes.
        _ = DetectEnvironmentAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    /// <summary>
    /// Restores the saved rectangle only if it is finite, at least the minimum size, and on a screen (§18.6).
    /// Otherwise the default size is kept and the window is centered.
    /// </summary>
    private static void RestorePlacement(Window window, WindowPlacementSettings? placement)
    {
        bool usable = placement is not null
                      && WindowPlacementSettings.IsUsable(placement.Left, placement.Top, placement.Width, placement.Height)
                      && placement.Width >= window.MinWidth && placement.Height >= window.MinHeight;

        if (placement is not null && usable)
        {
            var saved = new Rect(placement.Left, placement.Top, placement.Width, placement.Height);
            var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                   SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            usable = saved.IntersectsWith(screens);
        }

        if (!usable || placement is null)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = placement.Left;
        window.Top = placement.Top;
        window.Width = placement.Width;
        window.Height = placement.Height;
        if (placement.IsMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    private async Task DetectEnvironmentAsync()
    {
        try
        {
            EnvironmentInfo environment = await Container.GetRequiredService<EnvironmentDetector>()
                .DetectAsync(CancellationToken.None).ConfigureAwait(true);
            Container.GetRequiredService<AppState>().Environment = environment;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Environment detection failed");
        }
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Fatal(e.Exception, "Unhandled UI exception");
        MessageBox.Show(FriendlyMessage, "Storage Pilot");
        e.Handled = true;
    }
}
