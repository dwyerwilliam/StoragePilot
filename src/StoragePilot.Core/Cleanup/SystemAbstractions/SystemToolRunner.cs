using System.Diagnostics;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>The only place in Core that starts a process (TECHNICAL_SPEC 15.6.5). It runs executables under the system folder
/// only, with an argument list (never a command string), and it never kills a process (G-13).</summary>
public sealed class SystemToolRunner : ISystemToolRunner
{
    private readonly Serilog.ILogger _log;

    public SystemToolRunner(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public async Task<ToolResult> RunAsync(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ValidateExecutable(executablePath);
        ct.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows didn't start the tool.");

        // Both streams are read asynchronously so a full pipe cannot deadlock the tool.
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();

        bool exited;
        try
        {
            // The stop token is deliberately not passed here: a running tool is never interrupted (G-13).
            using var timeoutSource = new CancellationTokenSource(timeout);
            await process.WaitForExitAsync(timeoutSource.Token);
            exited = true;
        }
        catch (OperationCanceledException)
        {
            exited = false;
        }

        if (!exited)
        {
            // The process keeps running. Only our handles are released, and the pending reads are observed so they do not fail unobserved.
            _log.Warning("{Tool} did not finish within {Timeout}. It was left running.", Path.GetFileName(executablePath), timeout);
            Observe(stdout, stderr);
            process.Dispose();
            return new ToolResult(-1, TimedOut: true, string.Empty, string.Empty);
        }

        try
        {
            string output = await stdout;
            string error = await stderr;
            return new ToolResult(process.ExitCode, TimedOut: false, output, error);
        }
        finally
        {
            process.Dispose();
        }
    }

    /// <summary>Accepts only a fully qualified path strictly under the system folder (15.6.5). Anything else throws before a process starts.</summary>
    private static void ValidateExecutable(string executablePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(executablePath);
        if (!Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("The tool path must be fully qualified.", nameof(executablePath));
        }

        string full = PathUtil.Normalize(executablePath);
        string systemFolder = PathUtil.Normalize(System.Environment.SystemDirectory);
        if (!PathUtil.IsStrictlyUnder(full, systemFolder))
        {
            throw new ArgumentException("The tool must be in the Windows system folder.", nameof(executablePath));
        }
    }

    private void Observe(Task first, Task second)
    {
        ObserveFaults(first);
        ObserveFaults(second);
    }

    private void ObserveFaults(Task task) =>
        task.ContinueWith(
            finished => _log.Debug(finished.Exception, "A pending tool output read ended after a timeout."),
            TaskContinuationOptions.OnlyOnFaulted);
}
