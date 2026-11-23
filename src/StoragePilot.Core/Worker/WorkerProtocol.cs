using System.Text.Json;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Json;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Worker;

public enum WorkerMessageType { Started, Progress, ActionResult, Done, Error }

/// <summary>One line of the progress file written by the elevated worker (TECHNICAL_SPEC 16.3).</summary>
public sealed record WorkerMessage
{
    public required WorkerMessageType Type { get; init; }
    public required DateTime TimestampUtc { get; init; }
    public ActionProgress? Progress { get; init; }
    public ActionResult? Result { get; init; }
    public string? Error { get; init; }
    public int ExitCode { get; init; }
}

/// <summary>Every name, path rule and line format that the UI and the worker share (TECHNICAL_SPEC 16.2, 16.3).</summary>
public static class WorkerProtocol
{
    public const string Argument = "--elevated-worker";

    /// <summary>The worker refuses a plan that is older than this (16.5 step 4).</summary>
    internal static readonly TimeSpan MaxPlanAge = TimeSpan.FromMinutes(10);

    /// <summary>The worker refuses a plan file that is larger than this (16.5 step 4).</summary>
    internal const long MaxPlanBytes = 10L * 1024 * 1024;

    private const int IdLength = 32;

    /// <summary>Compact context: the shared context is indented, and one message must stay on one line.</summary>
    private static readonly StoragePilotJsonContext Compact =
        new(new JsonSerializerOptions(StoragePilotJsonContext.Default.Options) { WriteIndented = false });

    public static string PlanFileName(string id) => $"plan-{id}.json";       // id: Guid.ToString("N")
    public static string ProgressFileName(string id) => $"progress-{id}.jsonl";
    public static string CancelFileName(string id) => $"cancel-{id}.flag";

    /// <summary>One compact JSON line, no newline.</summary>
    public static string ToLine(WorkerMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return JsonSerializer.Serialize(message, Compact.WorkerMessage);
    }

    /// <summary>Null for a malformed line (logged by the caller).</summary>
    public static WorkerMessage? FromLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(line, Compact.WorkerMessage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>16.5 step 4. usersRoot and nowUtc are parameters so tests can use a sandbox and a fixed clock.
    /// Returns false with a reason in error when a path is not one the UI would have written.</summary>
    internal static bool ValidatePaths(string planPath, string progressPath, string cancelPath, string usersRoot,
                                       DateTime nowUtc, out string error)
    {
        error = string.Empty;
        if (!Path.IsPathFullyQualified(planPath) || !Path.IsPathFullyQualified(progressPath) || !Path.IsPathFullyQualified(cancelPath))
        {
            error = "A path is not fully qualified.";
            return false;
        }

        string plan = PathUtil.Normalize(planPath);
        string progress = PathUtil.Normalize(progressPath);
        string cancel = PathUtil.Normalize(cancelPath);
        string root = PathUtil.Normalize(usersRoot);

        // The file name is exactly plan-<32 lowercase hex>.json.
        string planName = Path.GetFileName(plan);
        if (!planName.StartsWith("plan-", StringComparison.Ordinal) || !planName.EndsWith(".json", StringComparison.Ordinal)
            || planName.Length != "plan-".Length + IdLength + ".json".Length)
        {
            error = "The plan file name is not valid.";
            return false;
        }

        string id = planName["plan-".Length..^".json".Length];
        if (!IsLowerHex(id))
        {
            error = "The plan id is not valid.";
            return false;
        }

        // The parent folder must be {UsersRoot}\<profile>\AppData\Local\StoragePilot\Work, checked segment by segment.
        string workFolder = Path.GetDirectoryName(plan) ?? string.Empty;
        if (!PathUtil.IsStrictlyUnder(workFolder, root))
        {
            error = "The plan is not under the user profiles.";
            return false;
        }

        string[] segments = Path.GetRelativePath(root, workFolder).Split('\\');
        if (segments.Length != 5
            || !PathUtil.PathEquals(segments[1], "AppData")
            || !PathUtil.PathEquals(segments[2], "Local")
            || !PathUtil.PathEquals(segments[3], "StoragePilot")
            || !PathUtil.PathEquals(segments[4], "Work")
            || string.IsNullOrWhiteSpace(segments[0]))
        {
            error = "The plan is not in the Work folder of a user profile.";
            return false;
        }

        // The progress and cancel files sit beside the plan and share its id.
        if (!PathUtil.PathEquals(Path.GetDirectoryName(progress) ?? string.Empty, workFolder)
            || !PathUtil.PathEquals(Path.GetFileName(progress), ProgressFileName(id))
            || !PathUtil.PathEquals(Path.GetDirectoryName(cancel) ?? string.Empty, workFolder)
            || !PathUtil.PathEquals(Path.GetFileName(cancel), CancelFileName(id)))
        {
            error = "The progress or cancel path does not match the plan.";
            return false;
        }

        // No folder of the chain and no file may be a reparse point (a link or a mount point).
        string profileFolder = Path.Join(root, segments[0]);
        if (IsReparseOrMissing(profileFolder, out error))
        {
            return false;
        }

        string current = profileFolder;
        foreach (string segment in segments[1..])
        {
            current = Path.Join(current, segment);
            if (IsReparseOrMissing(current, out error))
            {
                return false;
            }
        }

        if (!File.Exists(plan) || IsReparseOrMissing(plan, out error))
        {
            error = "The plan file is missing or is a link.";
            return false;
        }

        var info = new FileInfo(plan);
        if (info.Length <= 0 || info.Length > MaxPlanBytes)
        {
            error = "The plan file has an unexpected size.";
            return false;
        }

        if (info.LastWriteTimeUtc < nowUtc - MaxPlanAge)
        {
            error = "The plan is too old. Scan again and start the cleanup.";
            return false;
        }

        return true;
    }

    private static bool IsLowerHex(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        return text.Length == IdLength;
    }

    private static bool IsReparseOrMissing(string path, out string error)
    {
        error = string.Empty;
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                error = "A folder or file of the plan path is a link.";
                return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "A folder or file of the plan path is missing.";
            return true;
        }
    }
}
