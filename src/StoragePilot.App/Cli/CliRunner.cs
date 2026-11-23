using System.IO;
using System.Reflection;
using System.Text;
using Serilog;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Scanning;

namespace StoragePilot.App.Cli;

/// <summary>The command-line mode (TECHNICAL_SPEC 21.3). The exe is a GUI app, so nothing is written to a console: results go
/// to files and exit codes. The CLI never deletes anything and never starts the worker.</summary>
public static class CliRunner
{
    private const int ExitOk = 0;
    private const int ExitUnexpected = 1;
    private const int ExitInvalidArguments = 2;
    private const int ExitBelowThreshold = 4;

    /// <summary>Runs one CLI command and returns its exit code. Never writes to a console.</summary>
    public static int Run(string[] args)
    {
        try
        {
            AppLogging.ConfigureForCli(System.Environment.IsPrivilegedProcess);
            // The CLI has no UI thread, so blocking on the async work here is safe (no dispatcher, no synchronization context).
            return RunAsync(args, Log.Logger).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "The command line run failed unexpectedly.");
            return ExitUnexpected;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static async Task<int> RunAsync(string[] args, ILogger log)
    {
        log.Information("Command line arguments: {Arguments}", string.Join(" ", args));

        CliArguments? parsed = CliArguments.Parse(args, out string? error);
        if (parsed is null)
        {
            log.Error("Invalid command line: {Error}", error);
            return ExitInvalidArguments;
        }

        if (parsed.Clean)
        {
            log.Error("--clean is not supported in this version.");
            return ExitInvalidArguments;
        }

        if (parsed.Version)
        {
            if (parsed.ReportFolder is { } versionFolder)
            {
                Directory.CreateDirectory(versionFolder);
                File.WriteAllText(Path.Join(versionFolder, "version.txt"), InformationalVersion(), new UTF8Encoding(false));
            }

            return ExitOk;
        }

        if (parsed.ReportFolder is null)
        {
            // Threshold only: read the free space without a scan.
            VolumeInfo volume = VolumeInfo.Read(PathUtil.SystemDriveRoot);
            return BelowThreshold(volume, parsed.ThresholdPercent) ? ExitBelowThreshold : ExitOk;
        }

        return await WriteReportsAsync(parsed, log);
    }

    /// <summary>Scans the system drive read-only, evaluates the rules and writes the report files (21.3 step 5).</summary>
    private static async Task<int> WriteReportsAsync(CliArguments parsed, ILogger log)
    {
        PolicySettings policy = PolicyReader.Read(new RegistryPolicySource(), log);
        var paths = new SystemKnownPaths(log);
        EnvironmentInfo env = await new EnvironmentDetector(paths, log).DetectAsync(CancellationToken.None);

        var scanOptions = new ScanOptions
        {
            RootPath = PathUtil.SystemDriveRoot,
            IsElevated = System.Environment.IsPrivilegedProcess,
            KnownPaths = paths,
            OneDriveRoots = env.OneDriveAccounts.Select(account => account.UserFolder).ToList(),
        };
        ScanResult scan = await new Scanner(log).ScanAsync(scanOptions, null, CancellationToken.None);

        RuleCatalog catalog = RuleCatalogLoader.Load();
        var evaluator = new RuleEvaluator(
            catalog,
            paths,
            policy,
            new PreconditionChecker(new SystemProbe()),
            new ConfigMgrCacheClient(log),
            new RecycleBin(dryRun: true, log),   // only Query is used here
            new ProfileRemover(paths, log),
            log);
        var evaluationOptions = new EvaluationOptions { UserExclusions = policy.ExcludedPaths };
        IReadOnlyList<Finding> findings = await evaluator.EvaluateAsync(scan, env, evaluationOptions, CancellationToken.None);

        DateTime nowUtc = DateTime.UtcNow;
        ReportModel report = new ReportBuilder(policy).Build(scan, env, findings, cleanup: null, nowUtc);

        Directory.CreateDirectory(parsed.ReportFolder!);
        string baseName = $"report-{env.ComputerName}-{nowUtc:yyyyMMdd-HHmmss}";
        if (parsed.Format is ReportFormat.Json or ReportFormat.Both)
        {
            string path = Path.Join(parsed.ReportFolder, baseName + ".json");
            File.WriteAllText(path, JsonReportWriter.ToJson(report), new UTF8Encoding(false));
            log.Information("Wrote {Path}", path);
        }

        if (parsed.Format is ReportFormat.Html or ReportFormat.Both)
        {
            string path = Path.Join(parsed.ReportFolder, baseName + ".html");
            File.WriteAllText(path, HtmlReportWriter.ToHtml(report), new UTF8Encoding(false));
            log.Information("Wrote {Path}", path);
        }

        return BelowThreshold(scan.Volume, parsed.ThresholdPercent) ? ExitBelowThreshold : ExitOk;
    }

    private static bool BelowThreshold(VolumeInfo volume, int? thresholdPercent) =>
        thresholdPercent is int threshold && volume.FreePercent < threshold;

    private static string InformationalVersion() =>
        typeof(CliRunner).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(CliRunner).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";
}
