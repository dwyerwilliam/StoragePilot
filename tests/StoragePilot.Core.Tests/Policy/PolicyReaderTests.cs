using StoragePilot.Core.Policy;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Policy;

public sealed class PolicyReaderTests
{
    private static readonly Serilog.ILogger Log = Serilog.Core.Logger.None;

    [Fact]
    public void PolicyReader_DefaultsWhenEmpty()
    {
        PolicySettings policy = PolicyReader.Read(new FakePolicySource(), Log);

        Assert.False(policy.ReportOnly);
        Assert.False(policy.DisableElevation);
        Assert.Empty(policy.DisabledRules);
        Assert.Empty(policy.ForceDefaultOffRules);
        Assert.Equal("your IT team", policy.HelpdeskName);
        Assert.Null(policy.HelpdeskUrl);
        Assert.Null(policy.HelpdeskPhone);
        Assert.Equal(15, policy.LowSpaceWarningPercent);
        Assert.Equal(5, policy.CriticalSpacePercent);
        Assert.Null(policy.StaleProfileDays);
        Assert.Empty(policy.ProtectedProfiles);
        Assert.Null(policy.ConfigMgrCacheMinDays);
        Assert.Empty(policy.ExcludedPaths);
        Assert.True(policy.MachineAuditEnabled);
        Assert.False(policy.AllowCliClean);
        Assert.Null(policy.CustomRulesFile);
        Assert.False(policy.IsManaged);
    }

    [Fact]
    public void PolicyReader_ReadsEveryValue()
    {
        var source = new FakePolicySource()
            .Set("ReportOnly", 1)
            .Set("DisableElevation", 1)
            .Set("DisabledRules", new[] { "user.temp", "   ", "machine.x" })
            .Set("ForceDefaultOffRules", new[] { "user.downloads" })
            .Set("HelpdeskName", "IT Desk")
            .Set("HelpdeskUrl", "https://help.example.com/ticket")
            .Set("HelpdeskPhone", "555-0100")
            .Set("LowSpaceWarningPercent", 20)
            .Set("CriticalSpacePercent", 8)
            .Set("StaleProfileDays", 120)
            .Set("ProtectedProfiles", new[] { "S-1-5-21-1-2-3-1001", "CONTOSO\\alice" })
            .Set("ConfigMgrCacheMinDays", 14)
            .Set("MachineAuditEnabled", 0)
            .Set("AllowCliClean", 1)
            .Set("CustomRulesFile", @"C:\Rules\custom.json");

        PolicySettings policy = PolicyReader.Read(source, Log);

        Assert.True(policy.ReportOnly);
        Assert.True(policy.DisableElevation);
        Assert.Equal(2, policy.DisabledRules.Count);
        Assert.Contains("USER.TEMP", policy.DisabledRules);
        Assert.Contains("machine.x", policy.DisabledRules);
        Assert.Contains("user.downloads", policy.ForceDefaultOffRules);
        Assert.Equal("IT Desk", policy.HelpdeskName);
        Assert.Equal("https://help.example.com/ticket", policy.HelpdeskUrl);
        Assert.Equal("555-0100", policy.HelpdeskPhone);
        Assert.Equal(20, policy.LowSpaceWarningPercent);
        Assert.Equal(8, policy.CriticalSpacePercent);
        Assert.Equal(120, policy.StaleProfileDays);
        Assert.Equal(new[] { "S-1-5-21-1-2-3-1001", "CONTOSO\\alice" }, policy.ProtectedProfiles);
        Assert.Equal(14, policy.ConfigMgrCacheMinDays);
        Assert.False(policy.MachineAuditEnabled);
        Assert.True(policy.AllowCliClean);
        Assert.Equal(@"C:\Rules\custom.json", policy.CustomRulesFile);
        Assert.True(policy.IsManaged);
    }

    [Fact]
    public void PolicyReader_OutOfRangeUsesDefault()
    {
        var source = new FakePolicySource()
            .Set("ReportOnly", 2)
            .Set("LowSpaceWarningPercent", 0)
            .Set("StaleProfileDays", 29)
            .Set("ConfigMgrCacheMinDays", 400)
            .Set("HelpdeskPhone", new string('9', 41));

        PolicySettings policy = PolicyReader.Read(source, Log);

        Assert.False(policy.ReportOnly);
        Assert.Equal(15, policy.LowSpaceWarningPercent);
        Assert.Null(policy.StaleProfileDays);
        Assert.Null(policy.ConfigMgrCacheMinDays);
        Assert.Null(policy.HelpdeskPhone);
        Assert.True(policy.IsManaged);
    }

    [Fact]
    public void PolicyReader_WrongTypeUsesDefault()
    {
        var source = new FakePolicySource()
            .Set("ReportOnly", "1")
            .Set("LowSpaceWarningPercent", "20")
            .Set("DisabledRules", "user.temp")
            .Set("ExcludedPaths", 5)
            .Set("ProtectedProfiles", "alice")
            .Set("HelpdeskName", 5);

        PolicySettings policy = PolicyReader.Read(source, Log);

        Assert.False(policy.ReportOnly);
        Assert.Equal(15, policy.LowSpaceWarningPercent);
        Assert.Empty(policy.DisabledRules);
        Assert.Empty(policy.ExcludedPaths);
        Assert.Empty(policy.ProtectedProfiles);
        Assert.Equal("your IT team", policy.HelpdeskName);
    }

    [Theory]
    [InlineData("http://help.example.com")]
    [InlineData("ftp://help.example.com")]
    [InlineData("not a url")]
    public void PolicyReader_IgnoresNonHttpsHelpdeskUrl(string url)
    {
        var source = new FakePolicySource().Set("HelpdeskUrl", url);

        PolicySettings policy = PolicyReader.Read(source, Log);

        Assert.Null(policy.HelpdeskUrl);
    }

    [Fact]
    public void PolicyReader_CriticalNotBelowLowUsesDefaults()
    {
        PolicySettings equal = PolicyReader.Read(new FakePolicySource()
            .Set("LowSpaceWarningPercent", 10)
            .Set("CriticalSpacePercent", 10), Log);
        PolicySettings above = PolicyReader.Read(new FakePolicySource()
            .Set("LowSpaceWarningPercent", 10)
            .Set("CriticalSpacePercent", 12), Log);
        PolicySettings valid = PolicyReader.Read(new FakePolicySource()
            .Set("LowSpaceWarningPercent", 30)
            .Set("CriticalSpacePercent", 10), Log);

        Assert.Equal((15, 5), (equal.LowSpaceWarningPercent, equal.CriticalSpacePercent));
        Assert.Equal((15, 5), (above.LowSpaceWarningPercent, above.CriticalSpacePercent));
        Assert.Equal((30, 10), (valid.LowSpaceWarningPercent, valid.CriticalSpacePercent));
    }

    [Fact]
    public void PolicyReader_ExpandsAndNormalizesExcludedPaths()
    {
        var source = new FakePolicySource()
            .Set("ExcludedPaths", new[] { @"%SystemRoot%\Temp\..\Keep", @"relative\folder" });

        PolicySettings policy = PolicyReader.Read(source, Log);

        string expected = PathUtil.Normalize(System.Environment.ExpandEnvironmentVariables(@"%SystemRoot%\Temp\..\Keep"));
        Assert.Equal(new[] { expected }, policy.ExcludedPaths);
        Assert.DoesNotContain('%', policy.ExcludedPaths[0]);
    }

    [Fact]
    public void PolicyReader_IsManagedWhenAnyValuePresent()
    {
        PolicySettings empty = PolicyReader.Read(new FakePolicySource(), Log);
        PolicySettings invalidOnly = PolicyReader.Read(new FakePolicySource().Set("ReportOnly", "yes"), Log);

        Assert.False(empty.IsManaged);
        Assert.True(invalidOnly.IsManaged);
        Assert.False(invalidOnly.ReportOnly);
    }
}
