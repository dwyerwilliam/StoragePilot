namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Runs a Windows system tool (TECHNICAL_SPEC 15.6.5). Implementations accept only executables under the system folder.</summary>
public interface ISystemToolRunner
{
    Task<ToolResult> RunAsync(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct);
}

/// <summary>The exit code and output of one tool run. Output is for logs only and is never parsed (G-12).</summary>
public sealed record ToolResult(int ExitCode, bool TimedOut, string StandardOutput, string StandardError);
