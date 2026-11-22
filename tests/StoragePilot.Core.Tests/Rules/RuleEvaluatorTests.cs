using Serilog.Core;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Scanning;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Rules;

public sealed class RuleEvaluatorTests
{
    private static readonly DateTime Old = DateTime.UtcNow.AddDays(-30);

    private static RuleDefinition CatalogRule(string id) =>
        RuleCatalogLoader.Load().Find(id) ?? throw new InvalidOperationException($"Catalog rule {id} is missing.");

    private static UserProfileInfo Dana(TestSandbox sandbox) =>
        new("S-1-5-21-1000", "dana", sandbox.PathOf(Path.Join("Users", "dana")), IsInteractiveUser: true, IsProcessUser: true);

    private static EnvironmentInfo MakeEnvironment(UserProfileInfo profile, bool elevated) => new()
    {
        OsBuild = 26100,
        OsUbr = 1,
        OsDisplayVersion = "24H2",
        OsEdition = "Pro",
        ComputerName = "TEST-PC",
        IsElevated = elevated,
        ProcessUserName = "dana",
        ProcessUserSid = profile.Sid,
        InteractiveUser = null,
        Management = new ManagementSignals(),
        Profiles = [profile],
        OneDriveAccounts = [],
        CleanmgrAvailable = true,
    };

    private static async Task<ScanResult> ScanAsync(TestSandbox sandbox) =>
        await new Scanner(Logger.None).ScanAsync(
            new ScanOptions
            {
                RootPath = sandbox.Root,
                IsElevated = false,
                KnownPaths = new SandboxKnownPaths(sandbox),
            },
            null,
            CancellationToken.None);

    private static RuleEvaluator MakeEvaluator(TestSandbox sandbox, RuleCatalog catalog, PolicySettings? policy = null,
                                               FakeSystemProbe? probe = null) =>
        new(catalog,
            new SandboxKnownPaths(sandbox),
            policy ?? new PolicySettings(),
            new PreconditionChecker(probe ?? new FakeSystemProbe()),
            new FakeConfigMgrCacheClient(),
            new RecycleBin(dryRun: true, Logger.None),
            new FakeProfileRemover(),
            Logger.None);

    [Fact]
    public async Task RuleEvaluator_EstimatesFromScan()
    {
        using var sandbox = new TestSandbox();
        string temp = Path.Join("Users", "dana", "AppData", "Local", "Temp");
        sandbox.CreateFile(Path.Join(temp, "old.tmp"), 5000, creationUtc: Old, lastWriteUtc: Old);
        sandbox.CreateFile(Path.Join(temp, "new.tmp"), 5000, creationUtc: DateTime.UtcNow, lastWriteUtc: DateTime.UtcNow);
        UserProfileInfo dana = Dana(sandbox);
        ScanResult scan = await ScanAsync(sandbox);
        var catalog = new RuleCatalog([CatalogRule("user.temp")]);

        IReadOnlyList<Finding> findings = await MakeEvaluator(sandbox, catalog).EvaluateAsync(
            scan, MakeEnvironment(dana, elevated: false), new EvaluationOptions(), CancellationToken.None);

        Finding finding = Assert.Single(findings);
        Assert.Equal(FindingStatus.Available, finding.Status);
        Assert.Equal(1, finding.ItemCount);
        FindingItem item = Assert.Single(finding.Items);
        Assert.Equal(FindingItemKind.FolderContents, item.Kind);
        Assert.Equal(1, item.FileCount);
        Assert.True(finding.EstimatedBytes > 0);
        Assert.Equal(finding.EstimatedBytes, item.Bytes);
        Assert.Equal(SizeConfidence.Exact, finding.Confidence);
    }

    [Fact]
    public async Task RuleEvaluator_NeedsAdminWhenNotElevated()
    {
        using var sandbox = new TestSandbox();
        sandbox.CreateFile(Path.Join("Windows", "Temp", "setup.tmp"), 4096, creationUtc: Old, lastWriteUtc: Old);
        UserProfileInfo dana = Dana(sandbox);
        ScanResult scan = await ScanAsync(sandbox);
        var catalog = new RuleCatalog([CatalogRule("machine.windows-temp")]);

        IReadOnlyList<Finding> findings = await MakeEvaluator(sandbox, catalog).EvaluateAsync(
            scan, MakeEnvironment(dana, elevated: false), new EvaluationOptions(), CancellationToken.None);

        Assert.Equal(FindingStatus.NeedsAdmin, Assert.Single(findings).Status);
    }

    [Fact]
    public async Task RuleEvaluator_BlockedWhenProcessRunning()
    {
        using var sandbox = new TestSandbox();
        string temp = Path.Join("Users", "dana", "AppData", "Local", "Temp");
        sandbox.CreateFile(Path.Join(temp, "old.tmp"), 4096, creationUtc: Old, lastWriteUtc: Old);
        UserProfileInfo dana = Dana(sandbox);
        ScanResult scan = await ScanAsync(sandbox);
        RuleDefinition rule = CatalogRule("user.temp") with
        {
            Preconditions = new PreconditionDefinition
            {
                ProcessesNotRunning = [new ProcessRequirement("Teams", "Microsoft Teams")],
            },
        };
        var probe = new FakeSystemProbe();
        probe.RunningProcesses.Add("Teams");

        IReadOnlyList<Finding> findings = await MakeEvaluator(sandbox, new RuleCatalog([rule]), probe: probe).EvaluateAsync(
            scan, MakeEnvironment(dana, elevated: false), new EvaluationOptions(), CancellationToken.None);

        Finding finding = Assert.Single(findings);
        Assert.Equal(FindingStatus.Blocked, finding.Status);
        Assert.Equal("Close Microsoft Teams, then click Retry.", finding.BlockReason);
    }

    [Fact]
    public async Task RuleEvaluator_DisabledByPolicy()
    {
        using var sandbox = new TestSandbox();
        UserProfileInfo dana = Dana(sandbox);
        ScanResult scan = await ScanAsync(sandbox);
        var policy = new PolicySettings
        {
            DisabledRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "user.temp" },
        };

        IReadOnlyList<Finding> findings = await MakeEvaluator(sandbox, new RuleCatalog([CatalogRule("user.temp")]), policy).EvaluateAsync(
            scan, MakeEnvironment(dana, elevated: false), new EvaluationOptions(), CancellationToken.None);

        Assert.Equal(FindingStatus.DisabledByPolicy, Assert.Single(findings).Status);
    }

    [Fact]
    public async Task RuleEvaluator_OneRuleThrowingDoesNotBreakOthers()
    {
        using var sandbox = new TestSandbox();
        string temp = Path.Join("Users", "dana", "AppData", "Local", "Temp");
        sandbox.CreateFile(Path.Join(temp, "old.tmp"), 4096, creationUtc: Old, lastWriteUtc: Old);
        UserProfileInfo dana = Dana(sandbox);
        ScanResult scan = await ScanAsync(sandbox);

        // A special estimate id with no estimator throws inside the evaluator.
        RuleDefinition broken = CatalogRule("info.unaccounted") with { Id = "info.test-broken", Estimate = EstimateSource.Special };
        var catalog = new RuleCatalog([broken, CatalogRule("user.temp")]);

        IReadOnlyList<Finding> findings = await MakeEvaluator(sandbox, catalog).EvaluateAsync(
            scan, MakeEnvironment(dana, elevated: false), new EvaluationOptions(), CancellationToken.None);

        Assert.Equal(2, findings.Count);
        Assert.Equal(FindingStatus.NotApplicable, findings[0].Status);
        Assert.Equal(FindingStatus.Available, findings[1].Status);
    }
}
