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
        AppPaths.CleanOldWorkFiles();                     // added in Phase 8

        if (args.Length > 0 && args[0] == StoragePilot.Core.Worker.WorkerProtocol.Argument)   // added in Phase 8
        {
            // The elevated helper: no WPF object exists yet, and no window is shown (16.5).
            return StoragePilot.Core.Worker.WorkerHost.Run(args);
        }

        if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal))   // added in Phase 9
        {
            // The command-line mode: no window, results go to files and exit codes (21.3).
            return Cli.CliRunner.Run(args);
        }

        AppLogging.ConfigureForUi();   // §20.2
        // Required: Serilog creates the log file only on the first event.
        Log.Information("Storage Pilot {Version} started on Windows build {Build}",
            typeof(Program).Assembly.GetName().Version, System.Environment.OSVersion.Version.Build);

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
