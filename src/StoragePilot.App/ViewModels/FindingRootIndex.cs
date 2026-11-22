using Serilog;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>The expanded target roots of every finding, used for Explore badges (§18.6). Built once per scan.</summary>
public sealed class FindingRootIndex
{
    private readonly IReadOnlyList<FindingRoot> _roots;

    private FindingRootIndex(List<FindingRoot> roots)
    {
        _roots = roots;
    }

    public static FindingRootIndex Empty { get; } = new(new List<FindingRoot>());

    /// <summary>Resolves every target of every finding that is not NotApplicable or DisabledByPolicy, then expands it in the scan.</summary>
    public static FindingRootIndex Build(IReadOnlyList<Finding>? findings, ScanResult scan, EnvironmentInfo? env,
                                         IKnownPaths paths, ILogger log)
    {
        if (findings is null || env is null)
        {
            return Empty;
        }

        var expander = new TargetExpander(log);
        var resolver = new PathTokenResolver(paths, env.OneDriveAccounts);
        var roots = new List<FindingRoot>();
        foreach (Finding finding in findings)
        {
            if (finding.Status is FindingStatus.NotApplicable or FindingStatus.DisabledByPolicy)
            {
                continue;
            }

            try
            {
                AddRoots(finding, scan, resolver, expander, roots);
            }
            catch (Exception ex)
            {
                log.Warning(ex, "The folders of rule {RuleId} could not be indexed for badges", finding.Rule.Id);
            }
        }

        return new FindingRootIndex(roots);
    }

    /// <summary>The root that contains the path, the longest one when several do. Null when no rule covers it.</summary>
    public FindingRoot? Find(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        FindingRoot? best = null;
        foreach (FindingRoot root in _roots)
        {
            if (PathUtil.IsSameOrUnder(path, root.Path) && (best is null || root.Path.Length > best.Path.Length))
            {
                best = root;
            }
        }

        return best;
    }

    /// <summary>The badge text for a path, or null when no rule covers it.</summary>
    public string? BadgeFor(string? path) =>
        Find(path) is { } root ? (root.IsInfo ? "Explains: " : "Cleanable: ") + root.Title : null;

    private static void AddRoots(Finding finding, ScanResult scan, PathTokenResolver resolver,
                                 TargetExpander expander, List<FindingRoot> roots)
    {
        var scopes = new List<UserProfileInfo?>();
        if (finding.Profiles.Count == 0)
        {
            scopes.Add(null);
        }
        else
        {
            scopes.AddRange(finding.Profiles);
        }

        bool isInfo = finding.Rule.Safety == SafetyLevel.InfoOnly;
        foreach (TargetDefinition target in finding.Rule.Targets)
        {
            foreach (UserProfileInfo? profile in scopes)
            {
                foreach (string path in resolver.Resolve(target.Path, profile))
                {
                    if (target.Mode == TargetMode.File)
                    {
                        NodeRef? node = scan.FindNode(path);
                        if (node is { IsFile: true })
                        {
                            roots.Add(new FindingRoot(path, finding.Rule.Id, finding.Rule.Title, isInfo));
                        }

                        continue;
                    }

                    foreach (DirectoryNode dir in expander.ExpandInScan(path, scan))
                    {
                        roots.Add(new FindingRoot(dir.GetFullPath(), finding.Rule.Id, finding.Rule.Title, isInfo));
                    }
                }
            }
        }
    }

    /// <summary>One indexed root: the folder or file, the rule it belongs to, and whether the rule is information only.</summary>
    public sealed record FindingRoot(string Path, string RuleId, string Title, bool IsInfo);
}
