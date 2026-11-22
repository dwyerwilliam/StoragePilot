using Serilog;
using StoragePilot.Core.Logging;

namespace StoragePilot.App;

/// <summary>Process entry point. Phase 0: UI only (§18.2).</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (System.Environment.OSVersion.Version.Build < 22000)
        {
            System.Windows.MessageBox.Show("Storage Pilot requires Windows 11.", "Storage Pilot",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return 1;
        }

        AppPaths.EnsureUserFolders();
        AppLogging.ConfigureForUi();   // §20.2
        // Required: Serilog creates the log file only on the first event.
        Log.Information("Storage Pilot {Version} started on Windows build {Build}",
            typeof(Program).Assembly.GetName().Version, System.Environment.OSVersion.Version.Build);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
