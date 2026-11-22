using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Cleanup;

/// <summary>Audit tests write only inside a TestSandbox folder, never to AppPaths.UserAudit (TECHNICAL_SPEC 20.3).</summary>
public sealed class AuditLogTests
{
    private static AuditRecord Record(Guid session, string ruleId) => new()
    {
        TimestampUtc = DateTime.UtcNow,
        SessionId = session,
        RecordType = "Action",
        ProcessUser = "TESTPC\\dana",
        RuleId = ruleId,
        ActionType = "DeleteMatchingFiles",
        Bytes = 1024,
        Outcome = "Succeeded",
        Reason = "Line with a \"quote\" and a\nnewline",
    };

    private static SessionSummaryRecord Session(Guid session) => new()
    {
        SessionId = session,
        ComputerName = "TESTPC",
        StartedUtc = DateTime.UtcNow,
        FinishedUtc = DateTime.UtcNow,
        ProcessUser = "TESTPC\\dana",
        Elevated = false,
        WorkerUsed = false,
        FreeBytesBefore = 100,
        FreeBytesAfter = 200,
        Results = [new ActionResult { RuleId = "user.temp", Outcome = ActionOutcome.Succeeded, BytesFreed = 100 }],
    };

    [Fact]
    public void AuditLog_WritesOneLinePerRecord()
    {
        using var sandbox = new TestSandbox();
        string audit = sandbox.CreateDirectory("Audit");
        var log = new AuditLog(audit, null, FsTestHelpers.Log);
        Guid session = Guid.NewGuid();

        log.Write(Record(session, "user.temp"));
        log.Write(Record(session, "user.downloads-installers"));
        log.Write(Record(session, "user.recycle-bin"));
        log.WriteSession(Session(session));

        string[] actionLines = File.ReadAllLines(Path.Join(audit, $"audit-{DateTime.UtcNow:yyyyMM}.jsonl"));
        string[] sessionLines = File.ReadAllLines(Path.Join(audit, "sessions.jsonl"));
        Assert.Equal(3, actionLines.Length);
        Assert.Single(sessionLines);
        Assert.All(actionLines, line => Assert.Contains("\"recordType\":\"Action\"", line, StringComparison.Ordinal));
    }

    [Fact]
    public void AuditLog_ReadSessionsSkipsMalformedLines()
    {
        using var sandbox = new TestSandbox();
        string audit = sandbox.CreateDirectory("Audit");
        var log = new AuditLog(audit, null, FsTestHelpers.Log);
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();

        log.WriteSession(Session(first));
        File.AppendAllText(Path.Join(audit, "sessions.jsonl"), "{ this is not json\n");
        log.WriteSession(Session(second));

        IReadOnlyList<SessionSummaryRecord> sessions = log.ReadSessions();

        Assert.Equal(2, sessions.Count);
        Assert.Equal(first, sessions[0].SessionId);
        Assert.Equal(second, sessions[1].SessionId);
    }

    [Fact]
    public void AuditLog_MachineWriteWithoutMachineFolderWritesNothing()
    {
        using var sandbox = new TestSandbox();
        string audit = sandbox.CreateDirectory("Audit");
        var log = new AuditLog(audit, null, FsTestHelpers.Log);

        log.Write(Record(Guid.NewGuid(), "machine.windows-temp"), machine: true);

        Assert.Empty(Directory.EnumerateFiles(audit));
    }
}
