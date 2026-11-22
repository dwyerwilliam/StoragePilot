using System.Globalization;
using System.Text;
using System.Text.Json;
using StoragePilot.Core.Json;

namespace StoragePilot.Core.Logging;

/// <summary>JSON Lines audit files (TECHNICAL_SPEC 20.3). One record per line, appended and flushed per record.
/// Phase 7 uses the user folder only (machineAuditFolder is null).</summary>
public sealed class AuditLog
{
    /// <summary>Indented output would split a record over many lines, so audit lines use this compact context.</summary>
    private static readonly StoragePilotJsonContext Compact =
        new(new JsonSerializerOptions(StoragePilotJsonContext.Default.Options) { WriteIndented = false });

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _userAuditFolder;
    private readonly string? _machineAuditFolder;
    private readonly Serilog.ILogger _log;
    private readonly object _gate = new();

    /// <summary>machineAuditFolder is null until Phase 8 (and when MachineAuditEnabled is 0).</summary>
    public AuditLog(string userAuditFolder, string? machineAuditFolder, Serilog.ILogger log)
    {
        ArgumentException.ThrowIfNullOrEmpty(userAuditFolder);
        ArgumentNullException.ThrowIfNull(log);
        _userAuditFolder = userAuditFolder;
        _machineAuditFolder = machineAuditFolder;
        _log = log;
    }

    /// <summary>Appends to audit-YYYYMM.jsonl, where YYYYMM is the UTC month of TimestampUtc.
    /// machine: true with no machine folder writes nothing.</summary>
    public void Write(AuditRecord record, bool machine = false)
    {
        ArgumentNullException.ThrowIfNull(record);
        string? folder = FolderFor(machine);
        if (folder is null)
        {
            return;
        }

        string fileName = "audit-" + record.TimestampUtc.ToString("yyyyMM", CultureInfo.InvariantCulture) + ".jsonl";
        Append(folder, fileName, JsonSerializer.Serialize(record, Compact.AuditRecord));
    }

    /// <summary>Appends one session summary to sessions.jsonl.</summary>
    public void WriteSession(SessionSummaryRecord record, bool machine = false)
    {
        ArgumentNullException.ThrowIfNull(record);
        string? folder = FolderFor(machine);
        if (folder is null)
        {
            return;
        }

        Append(folder, "sessions.jsonl", JsonSerializer.Serialize(record, Compact.SessionSummaryRecord));
    }

    /// <summary>Reads the user folder's sessions in file order. Malformed lines are skipped with a Warning.</summary>
    public IReadOnlyList<SessionSummaryRecord> ReadSessions()
    {
        var sessions = new List<SessionSummaryRecord>();
        string file = Path.Join(_userAuditFolder, "sessions.jsonl");
        if (!File.Exists(file))
        {
            return sessions;
        }

        int lineNumber = 0;
        foreach (string line in File.ReadLines(file, Utf8))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                SessionSummaryRecord? session = JsonSerializer.Deserialize(line, Compact.SessionSummaryRecord);
                if (session is not null)
                {
                    sessions.Add(session);
                }
            }
            catch (JsonException ex)
            {
                _log.Warning(ex, "Skipped malformed line {LineNumber} in sessions.jsonl.", lineNumber);
            }
        }

        return sessions;
    }

    private string? FolderFor(bool machine) => machine ? _machineAuditFolder : _userAuditFolder;

    private void Append(string folder, string fileName, string line)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(folder);
            using var stream = new FileStream(Path.Join(folder, fileName), FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, Utf8);
            writer.Write(line);
            writer.Write('\n');
            writer.Flush();
        }
    }
}
