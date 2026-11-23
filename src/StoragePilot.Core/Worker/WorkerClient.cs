using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Json;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Native;

namespace StoragePilot.Core.Worker;

/// <summary>Runs the machine actions of a plan in the elevated worker process (TECHNICAL_SPEC 16.4). The UI writes the plan,
/// starts the worker with one UAC prompt, and reads its progress file. Files are the only channel: no pipes, no sockets.</summary>
public sealed class WorkerClient : IMachineActionHost
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _workFolder;
    private readonly Serilog.ILogger _log;

    public WorkerClient(string workFolder, Serilog.ILogger log)
    {
        ArgumentException.ThrowIfNullOrEmpty(workFolder);
        ArgumentNullException.ThrowIfNull(log);
        _workFolder = workFolder;
        _log = log;
    }

    public async Task<IReadOnlyList<ActionResult>> RunAsync(IReadOnlyList<CleanupAction> actions, CleanupPlan plan,
        IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(progress);
        if (actions.Count == 0)
        {
            return [];
        }

        string id = Guid.NewGuid().ToString("N");
        string planPath = Path.Join(_workFolder, WorkerProtocol.PlanFileName(id));
        string progressPath = Path.Join(_workFolder, WorkerProtocol.ProgressFileName(id));
        string cancelPath = Path.Join(_workFolder, WorkerProtocol.CancelFileName(id));

        try
        {
            Directory.CreateDirectory(_workFolder);
            CleanupPlan machinePlan = plan with { Actions = actions };
            string json = JsonSerializer.Serialize(machinePlan, StoragePilotJsonContext.Default.CleanupPlan);
            await File.WriteAllTextAsync(planPath, json, Utf8);

            return await RunWorkerAsync(actions, planPath, progressPath, cancelPath, progress, stopToken);
        }
        finally
        {
            DeleteOwnFiles(planPath, progressPath, cancelPath);
        }
    }

    /// <summary>Returns the complete lines written since offset, and advances offset past them. A line that is not finished
    /// (no newline yet) is not returned and is read again on the next call. partial holds that unfinished text.</summary>
    internal static IReadOnlyList<string> ReadNewLines(string progressPath, ref long offset, ref string partial)
    {
        if (!File.Exists(progressPath))
        {
            return [];
        }

        using var stream = new FileStream(progressPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length <= offset)
        {
            return [];
        }

        stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[stream.Length - offset];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        int lastNewline = buffer.AsSpan(0, total).LastIndexOf((byte)'\n');
        if (lastNewline < 0)
        {
            partial = Utf8.GetString(buffer, 0, total);
            return [];
        }

        string complete = Utf8.GetString(buffer, 0, lastNewline + 1);
        partial = Utf8.GetString(buffer, lastNewline + 1, total - lastNewline - 1);
        offset += lastNewline + 1;

        return complete.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToList();
    }

    private async Task<IReadOnlyList<ActionResult>> RunWorkerAsync(IReadOnlyList<CleanupAction> actions, string planPath,
        string progressPath, string cancelPath, IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        var startInfo = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,      // required for Verb = "runas"
            Verb = "runas",
        };
        startInfo.ArgumentList.Add(WorkerProtocol.Argument);
        startInfo.ArgumentList.Add(planPath);
        startInfo.ArgumentList.Add(progressPath);
        startInfo.ArgumentList.Add(cancelPath);

        Process? worker;
        try
        {
            worker = Process.Start(startInfo);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Win32Constants.ERROR_CANCELLED)
        {
            // The user declined the UAC prompt (FR-ELV-05).
            _log.Information("Administrator approval wasn't given. The machine actions were not run.");
            return Uniform(actions, ActionOutcome.NotRun, "Administrator approval wasn't given.");
        }

        if (worker is null)
        {
            _log.Error("The administrator helper could not be started.");
            return Uniform(actions, ActionOutcome.Failed, StoppedMessage);
        }

        using (worker)
        {
            var collected = new List<ActionResult>();
            long offset = 0;
            string partial = string.Empty;
            bool done = false;
            bool cancelRequested = false;

            while (true)
            {
                // A read after the process has exited sees everything the worker wrote.
                bool exitedBeforeRead = worker.HasExited;
                foreach (string line in ReadNewLines(progressPath, ref offset, ref partial))
                {
                    done |= HandleLine(line, progress, collected);
                }

                if (done || exitedBeforeRead)
                {
                    break;
                }

                if (stopToken.IsCancellationRequested && !cancelRequested)
                {
                    // Stop after the current item: the worker looks for this empty file (16.4 step 3).
                    File.WriteAllText(cancelPath, string.Empty);
                    cancelRequested = true;
                }

                await Task.Delay(PollInterval, CancellationToken.None);
            }

            if (!done)
            {
                _log.Error("The administrator helper ended without a Done message. It wrote {Count} results.", collected.Count);
            }

            return Match(actions, collected);
        }
    }

    /// <summary>Handles one progress line. Returns true for the Done message.</summary>
    private bool HandleLine(string line, IProgress<ActionProgress> progress, List<ActionResult> collected)
    {
        WorkerMessage? message = WorkerProtocol.FromLine(line);
        if (message is null)
        {
            _log.Warning("A progress line from the administrator helper could not be read and is ignored.");
            return false;
        }

        switch (message.Type)
        {
            case WorkerMessageType.Progress when message.Progress is not null:
                progress.Report(message.Progress);
                return false;
            case WorkerMessageType.ActionResult when message.Result is not null:
                collected.Add(message.Result);
                return false;
            case WorkerMessageType.Error:
                _log.Error("The administrator helper reported an error: {Error}", message.Error ?? "(no detail)");
                return false;
            case WorkerMessageType.Done:
                return true;
            default:
                return false;
        }
    }

    /// <summary>The worker writes one result per action, in plan order. An action with no matching result failed.</summary>
    private IReadOnlyList<ActionResult> Match(IReadOnlyList<CleanupAction> actions, IReadOnlyList<ActionResult> collected)
    {
        var results = new List<ActionResult>(actions.Count);
        for (int i = 0; i < actions.Count; i++)
        {
            bool matches = i < collected.Count && string.Equals(collected[i].RuleId, actions[i].RuleId, StringComparison.Ordinal);
            results.Add(matches
                ? collected[i]
                : new ActionResult { RuleId = actions[i].RuleId, Outcome = ActionOutcome.Failed, Message = StoppedMessage });
        }

        return results;
    }

    private static IReadOnlyList<ActionResult> Uniform(IReadOnlyList<CleanupAction> actions, ActionOutcome outcome, string message) =>
        actions.Select(action => new ActionResult { RuleId = action.RuleId, Outcome = outcome, Message = message }).ToList();

    private void DeleteOwnFiles(params string[] paths)
    {
        foreach (string path in paths)
        {
            try
            {
                AppPaths.DeleteOwnFile(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _log.Warning(ex, "A worker file could not be removed: {Path}", path);
            }
        }
    }

    private const string StoppedMessage = "The administrator helper stopped unexpectedly.";
}
