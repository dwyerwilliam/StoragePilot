using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Reporting;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Reporting;

public sealed class ReportBuilderTests
{
    private static readonly UserProfileInfo Profile = new("S-1-5-21-1-1-1-1000", "dana", @"C:\Users\dana", true, true);

    /// <summary>A scan built by hand: root, folders, and the volume totals (the Aggregator is not used here).</summary>
    internal static ScanResult MakeScan(DirectoryNode root, long volumeTotal, long volumeFree) => new()
    {
        Root = root,
        Volume = new VolumeInfo(@"C:\", "NTFS", string.Empty, volumeTotal, volumeFree),
        Extensions = new ExtensionTable(),
        ExtensionStats = Array.Empty<ExtensionStat>(),
        StartedUtc = DateTime.UtcNow,
        Duration = TimeSpan.FromSeconds(12),
        WasElevated = true,
        HardLinksResolved = true,
        FilesScanned = 3,
        DirectoriesScanned = 2,
        AccessDeniedCount = 0,
        ErrorCount = 0,
        AccessDeniedPaths = Array.Empty<string>(),
    };

    /// <summary>A folder under parent with the given total and files (files are not summed by this helper).</summary>
    internal static DirectoryNode AddDir(DirectoryNode parent, string name, long allocated, params FileRecord[] files)
    {
        var node = new DirectoryNode(name, parent, 0, 0, 0, 0);
        parent.Children.Add(node);
        node.Files = files;
        node.TotalAllocated = allocated;
        return node;
    }

    internal static DirectoryNode MakeRoot(long allocated, params FileRecord[] files)
    {
        var root = new DirectoryNode(@"C:\", null, 0, 0, 0, 0)
        {
            Files = files,
            TotalAllocated = allocated,
        };
        return root;
    }

    internal static Finding MakeFinding(RuleDefinition rule, FindingStatus status, long bytes = 10) => new()
    {
        Rule = rule,
        Status = status,
        EstimatedBytes = bytes,
        Confidence = SizeConfidence.Exact,
        ItemCount = 1,
        Items = [],
        Profiles = [],
        DefaultSelected = false,
    };

    /// <summary>A small, valid model. Volume: 1000 total, 100 free. Root: 170 allocated, so 730 is unknown space.</summary>
    internal static ReportModel BuildModel(EnvironmentInfo? env = null, PolicySettings? policy = null,
                                           IReadOnlyList<Finding>? findings = null, CleanupSessionResult? cleanup = null)
    {
        DirectoryNode root = MakeRoot(170, new FileRecord { Name = "a.bin", Allocated = 100, Category = Category.Developer });
        AddDir(root, "Windows", 120);
        ScanResult scan = MakeScan(root, 1000, 100);
        var builder = new ReportBuilder(policy ?? new PolicySettings());
        return builder.Build(scan, env ?? FsTestHelpers.MakeEnvironment(Profile), findings ?? [], cleanup,
                             new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void ReportBuilder_TopFoldersAreDepthOneToThree()
    {
        DirectoryNode root = MakeRoot(1000);
        DirectoryNode a = AddDir(root, "A", 300);
        DirectoryNode b = AddDir(a, "B", 200);
        DirectoryNode c = AddDir(b, "C", 100);
        AddDir(c, "D", 50);
        AddDir(root, "E", 400);
        var builder = new ReportBuilder(new PolicySettings());

        ReportModel model = builder.Build(MakeScan(root, 2000, 1000), FsTestHelpers.MakeEnvironment(Profile), [], null,
                                          DateTime.UtcNow);

        // Depth 0 (the root) and depth 4 (D) are excluded. Largest first.
        Assert.Equal(new[] { "E", "A", "B", "C" }, model.TopFolders.Select(folder => Path.GetFileName(folder.Path)));
        Assert.Equal(new long[] { 400, 300, 200, 100 }, model.TopFolders.Select(folder => folder.Bytes));
    }

    [Fact]
    public void ReportBuilder_CategoriesIncludeUnknownSpace()
    {
        DirectoryNode root = MakeRoot(170,
            new FileRecord { Name = "a.bin", Allocated = 100, Category = Category.Developer },
            new FileRecord { Name = "b.bin", Allocated = 50, Category = Category.Developer },
            new FileRecord { Name = "c.ost", Allocated = 20, Category = Category.MailData });
        ScanResult scan = MakeScan(root, 1000, 100);
        var builder = new ReportBuilder(new PolicySettings());

        ReportModel model = builder.Build(scan, FsTestHelpers.MakeEnvironment(Profile), [], null, DateTime.UtcNow);

        // Unknown space is the used space that the scan did not attribute: 900 used - 170 attributed = 730.
        Assert.Contains(model.Categories, category => category.Category == "Unknown space" && category.Bytes == 730);
        Assert.Equal(900, model.Categories.Sum(category => category.Bytes));
        Assert.Equal("Unknown space", model.Categories[0].Category);
    }

    [Fact]
    public void ReportBuilder_SkipsDisabledByPolicy()
    {
        RuleDefinition rule = FsTestHelpers.UserRule("user.test", ActionType.DeleteMatchingFiles);
        var findings = new List<Finding>
        {
            MakeFinding(rule, FindingStatus.Available),
            MakeFinding(rule with { Id = "user.disabled" }, FindingStatus.DisabledByPolicy),
        };

        ReportModel model = BuildModel(findings: findings);

        ReportFinding kept = Assert.Single(model.Findings);
        Assert.Equal("user.test", kept.Id);
        Assert.Equal("Available", kept.Status);
    }
}
