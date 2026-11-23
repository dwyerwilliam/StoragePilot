using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Tests.Infrastructure;
using StoragePilot.Core.Worker;
using Xunit;

namespace StoragePilot.Core.Tests.Worker;

/// <summary>Protocol tests for the worker files. Every file is inside a TestSandbox, and the clock is fixed.</summary>
public sealed class WorkerProtocolTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);

    private const string ProfileWork = "Users\\dana\\AppData\\Local\\StoragePilot\\Work";

    /// <summary>Creates a fresh plan in the sandbox's Work folder and returns the three paths the UI would pass.</summary>
    private static (string Plan, string Progress, string Cancel, string Id) CreateSession(TestSandbox sandbox, DateTime lastWriteUtc)
    {
        string id = Guid.NewGuid().ToString("N");
        string plan = sandbox.CreateFile(Path.Join(ProfileWork, WorkerProtocol.PlanFileName(id)), 128, lastWriteUtc: lastWriteUtc);
        string progress = sandbox.PathOf(Path.Join(ProfileWork, WorkerProtocol.ProgressFileName(id)));
        string cancel = sandbox.PathOf(Path.Join(ProfileWork, WorkerProtocol.CancelFileName(id)));
        return (plan, progress, cancel, id);
    }

    [Fact]
    public void WorkerProtocol_RoundTripsOneLinePerMessage()
    {
        var messages = new[]
        {
            new WorkerMessage { Type = WorkerMessageType.Started, TimestampUtc = FixedNowUtc },
            new WorkerMessage
            {
                Type = WorkerMessageType.Progress,
                TimestampUtc = FixedNowUtc,
                Progress = new ActionProgress("machine.windows-update-cache", 3, -1, 4096, @"C:\Windows\SoftwareDistribution\Download\a.cab"),
            },
            new WorkerMessage
            {
                Type = WorkerMessageType.ActionResult,
                TimestampUtc = FixedNowUtc,
                Result = new ActionResult { RuleId = "machine.windows-update-cache", Outcome = ActionOutcome.Succeeded, BytesFreed = 42, Message = "ok" },
            },
            new WorkerMessage { Type = WorkerMessageType.Error, TimestampUtc = FixedNowUtc, Error = "A line\nwith a break" },
            new WorkerMessage { Type = WorkerMessageType.Done, TimestampUtc = FixedNowUtc, ExitCode = 0 },
        };

        foreach (WorkerMessage message in messages)
        {
            string line = WorkerProtocol.ToLine(message);
            Assert.DoesNotContain('\n', line);
            Assert.DoesNotContain('\r', line);

            WorkerMessage? back = WorkerProtocol.FromLine(line);
            Assert.NotNull(back);
            Assert.Equal(message.Type, back.Type);
            Assert.Equal(message.TimestampUtc, back.TimestampUtc);
            Assert.Equal(message.Progress, back.Progress);
            Assert.Equal(message.Error, back.Error);
            Assert.Equal(message.ExitCode, back.ExitCode);
            Assert.Equal(message.Result?.RuleId, back.Result?.RuleId);
            Assert.Equal(message.Result?.Outcome, back.Result?.Outcome);
            Assert.Equal(message.Result?.BytesFreed, back.Result?.BytesFreed);
        }

        Assert.Null(WorkerProtocol.FromLine("{ not json"));
        Assert.Null(WorkerProtocol.FromLine(string.Empty));
    }

    [Fact]
    public void WorkerProtocol_RejectsPlanWithWrongName()
    {
        using var sandbox = new TestSandbox();
        var (_, progress, cancel, _) = CreateSession(sandbox, FixedNowUtc);
        string wrongName = sandbox.CreateFile(Path.Join(ProfileWork, "plan.json"), 128, lastWriteUtc: FixedNowUtc);

        bool valid = WorkerProtocol.ValidatePaths(wrongName, progress, cancel, sandbox.PathOf("Users"), FixedNowUtc, out string error);

        Assert.False(valid);
        Assert.Equal("The plan file name is not valid.", error);
    }

    [Fact]
    public void WorkerProtocol_RejectsPlanOutsideWorkFolder()
    {
        using var sandbox = new TestSandbox();
        string id = Guid.NewGuid().ToString("N");
        string plan = sandbox.CreateFile(Path.Join("Users\\dana\\Desktop", WorkerProtocol.PlanFileName(id)), 128, lastWriteUtc: FixedNowUtc);
        string progress = sandbox.PathOf(Path.Join("Users\\dana\\Desktop", WorkerProtocol.ProgressFileName(id)));
        string cancel = sandbox.PathOf(Path.Join("Users\\dana\\Desktop", WorkerProtocol.CancelFileName(id)));

        bool valid = WorkerProtocol.ValidatePaths(plan, progress, cancel, sandbox.PathOf("Users"), FixedNowUtc, out string error);

        Assert.False(valid);
        Assert.Equal("The plan is not in the Work folder of a user profile.", error);
    }

    [Fact]
    public void WorkerProtocol_RejectsOldPlan()
    {
        using var sandbox = new TestSandbox();
        var (plan, progress, cancel, _) = CreateSession(sandbox, FixedNowUtc.AddHours(-1));

        bool valid = WorkerProtocol.ValidatePaths(plan, progress, cancel, sandbox.PathOf("Users"), FixedNowUtc, out string error);

        Assert.False(valid);
        Assert.Equal("The plan is too old. Scan again and start the cleanup.", error);
    }

    [Fact]
    public void WorkerProtocol_RejectsMismatchedProgressPath()
    {
        using var sandbox = new TestSandbox();
        var (plan, _, cancel, _) = CreateSession(sandbox, FixedNowUtc);
        string otherProgress = sandbox.PathOf(Path.Join(ProfileWork, WorkerProtocol.ProgressFileName(Guid.NewGuid().ToString("N"))));

        bool valid = WorkerProtocol.ValidatePaths(plan, otherProgress, cancel, sandbox.PathOf("Users"), FixedNowUtc, out string error);

        Assert.False(valid);
        Assert.Equal("The progress or cancel path does not match the plan.", error);
    }

    [Fact]
    public void WorkerProtocol_AcceptsFreshPlan()
    {
        using var sandbox = new TestSandbox();
        var (plan, progress, cancel, _) = CreateSession(sandbox, FixedNowUtc.AddMinutes(-2));

        bool valid = WorkerProtocol.ValidatePaths(plan, progress, cancel, sandbox.PathOf("Users"), FixedNowUtc, out string error);

        Assert.True(valid);
        Assert.Equal(string.Empty, error);
    }
}
