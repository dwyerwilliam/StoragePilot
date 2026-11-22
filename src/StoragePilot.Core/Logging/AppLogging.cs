using Serilog;
using Serilog.Events;

namespace StoragePilot.Core.Logging;

/// <summary>Configures the global Serilog logger for the UI, the worker and the CLI (§20.2).</summary>
public static class AppLogging
{
    public static void ConfigureForUi() => Configure(AppPaths.UserLogs, "app");
    public static void ConfigureForWorker() => Configure(AppPaths.MachineLogs, "worker");
    public static void ConfigureForCli(bool elevated) =>
        Configure(elevated ? AppPaths.MachineLogs : AppPaths.UserLogs, "cli");

    private static void Configure(string logFolder, string prefix)
    {
        Directory.CreateDirectory(logFolder);

        // A human can raise the level to Debug by creating an empty debug.flag (§20.2).
        var minimum = File.Exists(Path.Join(AppPaths.UserRoot, "debug.flag"))
            ? LogEventLevel.Debug
            : LogEventLevel.Information;

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Is(minimum)
            .Enrich.WithProperty("Pid", Environment.ProcessId)
            .WriteTo.File(
                path: Path.Join(logFolder, $"{prefix}-.log"),          // prefix: app | worker | cli
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-ddTHH:mm:ss.fffzzz} [{Level:u3}] ({Pid}) {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }
}
