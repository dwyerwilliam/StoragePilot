using StoragePilot.Core.Rules;
using Xunit;

namespace StoragePilot.Core.Tests.Rules;

public sealed class RuleOverridesTests
{
    private static RuleDefinition Rule(string id) =>
        RuleCatalogLoader.Load().Find(id) ?? throw new InvalidOperationException($"Catalog rule {id} is missing.");

    [Fact]
    public void RuleOverrides_CanOnlyRaiseAges()
    {
        RuleDefinition temp = Rule("user.temp");
        int catalogAge = temp.Targets[0].MinAgeDays;

        RuleDefinition lower = RuleOverrides.Apply(temp, new Dictionary<string, int> { ["user.temp"] = 0 }, 1L << 30);
        RuleDefinition higher = RuleOverrides.Apply(temp, new Dictionary<string, int> { ["user.temp"] = catalogAge + 10 }, 1L << 30);

        Assert.Equal(catalogAge, lower.Targets[0].MinAgeDays);
        Assert.Equal(catalogAge + 10, higher.Targets[0].MinAgeDays);
    }

    [Fact]
    public void RuleOverrides_RaisesOneDriveAgeParameterOnly()
    {
        RuleDefinition oneDrive = Rule("user.onedrive-free-up-space");
        string catalogDays = oneDrive.Action.Parameters["minDaysSinceWrite"];

        RuleDefinition lower = RuleOverrides.Apply(oneDrive, new Dictionary<string, int> { ["user.onedrive-free-up-space"] = 1 }, 1L << 30);
        RuleDefinition higher = RuleOverrides.Apply(oneDrive, new Dictionary<string, int> { ["user.onedrive-free-up-space"] = 45 }, 1L << 30);

        Assert.Equal(catalogDays, lower.Action.Parameters["minDaysSinceWrite"]);
        Assert.Equal("45", higher.Action.Parameters["minDaysSinceWrite"]);
    }

    [Fact]
    public void RuleOverrides_IgnoresAgeForRulesOutsideTheList()
    {
        RuleDefinition machineTemp = Rule("machine.windows-temp");

        RuleDefinition result = RuleOverrides.Apply(machineTemp, new Dictionary<string, int> { ["machine.windows-temp"] = 999 }, 1L << 30);

        Assert.Equal(machineTemp.Targets[0].MinAgeDays, result.Targets[0].MinAgeDays);
    }

    [Fact]
    public void RuleOverrides_ClampsLargeFileThreshold()
    {
        RuleDefinition largeFiles = Rule("user.large-files");
        const long mb = 1L << 20;
        const long gb = 1L << 30;

        long tooSmall = RuleOverrides.Apply(largeFiles, new Dictionary<string, int>(), 1 * mb).Targets[0].MinFileBytes;
        long tooLarge = RuleOverrides.Apply(largeFiles, new Dictionary<string, int>(), 50 * gb).Targets[0].MinFileBytes;
        long inRange = RuleOverrides.Apply(largeFiles, new Dictionary<string, int>(), 2 * gb).Targets[0].MinFileBytes;

        Assert.Equal(100 * mb, tooSmall);
        Assert.Equal(10 * gb, tooLarge);
        Assert.Equal(2 * gb, inRange);
    }
}
