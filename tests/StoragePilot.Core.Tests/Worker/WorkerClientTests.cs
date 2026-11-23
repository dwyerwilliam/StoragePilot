using StoragePilot.Core.Tests.Infrastructure;
using StoragePilot.Core.Worker;
using Xunit;

namespace StoragePilot.Core.Tests.Worker;

public sealed class WorkerClientTests
{
    [Fact]
    public void WorkerClient_ReadsOnlyCompleteLines()
    {
        using var sandbox = new TestSandbox();
        string progress = sandbox.PathOf("progress.jsonl");
        File.WriteAllText(progress, "line one\nline two\npartial");
        long offset = 0;
        string partial = string.Empty;

        // Only the two finished lines are returned. The unfinished tail stays unread.
        IReadOnlyList<string> first = WorkerClient.ReadNewLines(progress, ref offset, ref partial);
        Assert.Equal(new[] { "line one", "line two" }, first);
        Assert.Equal("partial", partial);

        // Nothing new has been completed, so nothing is returned.
        Assert.Empty(WorkerClient.ReadNewLines(progress, ref offset, ref partial));

        // Finishing the tail makes it a complete line, and only that line is returned.
        File.AppendAllText(progress, " line\n");
        IReadOnlyList<string> second = WorkerClient.ReadNewLines(progress, ref offset, ref partial);
        Assert.Equal(new[] { "partial line" }, second);
        Assert.Equal(string.Empty, partial);

        Assert.Empty(WorkerClient.ReadNewLines(progress, ref offset, ref partial));
    }

    [Fact]
    public void WorkerClient_ReadsNothingWhenFileIsMissing()
    {
        using var sandbox = new TestSandbox();
        long offset = 0;
        string partial = string.Empty;

        Assert.Empty(WorkerClient.ReadNewLines(sandbox.PathOf("missing.jsonl"), ref offset, ref partial));
        Assert.Equal(0, offset);
    }
}
