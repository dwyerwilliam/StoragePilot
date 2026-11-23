using System.Text.Json;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Reporting;

public sealed class ReportWritersTests
{
    [Fact]
    public void JsonReportWriter_ProducesValidJson()
    {
        ReportModel model = ReportBuilderTests.BuildModel();

        string json = JsonReportWriter.ToJson(model);

        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        Assert.True(document.RootElement.TryGetProperty("computerName", out JsonElement computerName));
        Assert.Equal("TESTPC", computerName.GetString());
        Assert.True(document.RootElement.TryGetProperty("schemaVersion", out JsonElement schemaVersion));
        Assert.Equal(1, schemaVersion.GetInt32());
    }

    [Fact]
    public void HtmlReportWriter_EncodesTextAndHasNoScript()
    {
        var env = FsTestHelpers.MakeEnvironment(new UserProfileInfo("S-1-5-21-1-1-1-1000", "dana", @"C:\Users\dana", true, true))
            with { ComputerName = "<b>PC</b>" };
        RuleDefinition rule = FsTestHelpers.UserRule("user.test", StoragePilot.Core.Rules.ActionType.DeleteMatchingFiles)
            with { Title = "<script>alert(1)</script>" };
        var findings = new List<Finding> { ReportBuilderTests.MakeFinding(rule, FindingStatus.Available) };
        ReportModel model = ReportBuilderTests.BuildModel(env: env, findings: findings);

        string html = HtmlReportWriter.ToHtml(model);

        Assert.Contains("&lt;b&gt;PC&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>PC", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TicketSummaryWriter_AtMost25Lines()
    {
        var policy = new PolicySettings { HelpdeskName = "IT Desk", HelpdeskPhone = "555-0100" };
        RuleDefinition rule = FsTestHelpers.MachineRule("machine.test", StoragePilot.Core.Rules.ActionType.WindowsUpdateCache);
        var findings = new List<Finding>();
        for (int i = 0; i < 30; i++)
        {
            findings.Add(ReportBuilderTests.MakeFinding(rule with { Id = $"machine.need-{i}" }, FindingStatus.NeedsAdmin, 1000L + i));
        }

        var results = new List<ActionResult>();
        for (int i = 0; i < 30; i++)
        {
            results.Add(new ActionResult
            {
                RuleId = $"machine.refused-{i}",
                Outcome = ActionOutcome.NotRun,
                Message = "Administrator approval wasn't given.",
            });
        }

        var cleanup = new CleanupSessionResult
        {
            SessionId = Guid.NewGuid(),
            StartedUtc = DateTime.UtcNow,
            FinishedUtc = DateTime.UtcNow,
            FreeBytesBefore = 100,
            FreeBytesAfter = 200,
            Results = results,
        };
        ReportModel model = ReportBuilderTests.BuildModel(policy: policy, findings: findings, cleanup: cleanup);

        string text = TicketSummaryWriter.ToText(model, policy);

        Assert.True(text.Split('\n').Length <= 25, text);
        Assert.Contains("Needs IT:", text);
        Assert.Contains("Contact: IT Desk 555-0100", text);
    }
}
