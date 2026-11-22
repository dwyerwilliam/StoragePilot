using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;

namespace StoragePilot.Core.Rules;

/// <summary>User choices that affect evaluation. Lives in RuleEvaluator.cs (G-21).</summary>
public sealed record EvaluationOptions
{
    public IReadOnlyList<string> UserExclusions { get; init; } = [];                                   // normalized full paths
    public IReadOnlyDictionary<string, int> MinAgeOverrides { get; init; } = new Dictionary<string, int>();
    public long LargeFileThresholdBytes { get; init; } = 1L << 30;
}

/// <summary>Inputs shared by all estimators during one evaluation.</summary>
internal sealed record EvalContext(ScanResult Scan, EnvironmentInfo Env, EvaluationOptions Options,
                                   PathTokenResolver Resolver, DateTime NowUtc, CancellationToken Ct);

/// <summary>What an estimator produced. Override forces the final status (NothingFound or NotApplicable).</summary>
internal sealed record Estimate(long Bytes, SizeConfidence Confidence, long ItemCount,
                                List<FindingItem> Items, FindingStatus? Override = null);

/// <summary>Evaluates every catalog rule against a scan (§12.8). The estimators are in RuleEvaluator.Scan.cs and
/// RuleEvaluator.Special.cs. Each rule is isolated: one rule throwing becomes NotApplicable and never affects the others.</summary>
public sealed partial class RuleEvaluator
{
    private const int MaxItemsPerFinding = 2000;

    private readonly RuleCatalog _catalog;
    private readonly IKnownPaths _paths;
    private readonly PolicySettings _policy;
    private readonly PreconditionChecker _preconditions;
    private readonly IConfigMgrCacheClient _configMgr;
    private readonly RecycleBin _recycleBin;
    private readonly IProfileRemover _profileRemover;
    private readonly TargetExpander _expander;
    private readonly Serilog.ILogger _log;

    public RuleEvaluator(RuleCatalog catalog, IKnownPaths paths, PolicySettings policy,
                         PreconditionChecker preconditions, IConfigMgrCacheClient configMgr,
                         RecycleBin recycleBin, IProfileRemover profileRemover, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(preconditions);
        ArgumentNullException.ThrowIfNull(configMgr);
        ArgumentNullException.ThrowIfNull(recycleBin);
        ArgumentNullException.ThrowIfNull(profileRemover);
        ArgumentNullException.ThrowIfNull(log);
        _catalog = catalog;
        _paths = paths;
        _policy = policy;
        _preconditions = preconditions;
        _configMgr = configMgr;
        _recycleBin = recycleBin;
        _profileRemover = profileRemover;
        _log = log;
        _expander = new TargetExpander(log);
    }

    /// <summary>Runs on a background thread (Task.Run). Findings come back in catalog order.</summary>
    public Task<IReadOnlyList<Finding>> EvaluateAsync(ScanResult scan, EnvironmentInfo env,
        EvaluationOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run<IReadOnlyList<Finding>>(() => EvaluateAll(scan, env, options, cancellationToken), cancellationToken);
    }

    private IReadOnlyList<Finding> EvaluateAll(ScanResult scan, EnvironmentInfo env, EvaluationOptions options,
                                               CancellationToken cancellationToken)
    {
        var resolver = new PathTokenResolver(_paths, env.OneDriveAccounts);
        DateTime nowUtc = DateTime.UtcNow;
        var findings = new List<Finding>(_catalog.Rules.Count);
        foreach (RuleDefinition catalogRule in _catalog.Rules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                RuleDefinition rule = RuleOverrides.Apply(catalogRule, options.MinAgeOverrides, options.LargeFileThresholdBytes);
                var context = new EvalContext(scan, env, options, resolver, nowUtc, cancellationToken);
                findings.Add(EvaluateRule(rule, context));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Rule {RuleId} could not be evaluated. It is shown as not applicable.", catalogRule.Id);
                findings.Add(Simple(catalogRule, FindingStatus.NotApplicable));
            }
        }

        return findings;
    }

    /// <summary>Evaluation steps 1-7 of §12.8, in order.</summary>
    private Finding EvaluateRule(RuleDefinition rule, EvalContext ctx)
    {
        // 1. Policy.
        if (_policy.DisabledRules.Contains(rule.Id))
        {
            return Simple(rule, FindingStatus.DisabledByPolicy);
        }

        // 2. Signals.
        if (!SignalsPresent(rule, ctx.Env))
        {
            return Simple(rule, FindingStatus.NotApplicable);
        }

        // 3. Profiles.
        IReadOnlyList<UserProfileInfo> profiles = SelectProfiles(rule, ctx.Env);
        if (rule.Scope == RuleScope.User && profiles.Count == 0)
        {
            return Simple(rule, FindingStatus.NotApplicable);
        }

        // 4 and 5. Estimate and items.
        Estimate estimate = EstimateRule(rule, profiles, ctx);
        if (estimate.Override == FindingStatus.NotApplicable)
        {
            return Simple(rule, FindingStatus.NotApplicable);
        }

        // 6. Status, first match wins.
        FindingStatus status;
        string? blockReason = null;
        if (estimate.Override is { } forced)
        {
            status = forced;
        }
        else if (estimate.Bytes == 0 && estimate.Confidence != SizeConfidence.Unknown && estimate.Items.Count == 0)
        {
            status = FindingStatus.NothingFound;
        }
        else
        {
            PreconditionResult precondition = _preconditions.Check(rule, ctx.Env);
            if (!precondition.Satisfied)
            {
                status = FindingStatus.Blocked;
                blockReason = precondition.BlockReason;
            }
            else if (rule.Scope == RuleScope.Machine && !ctx.Env.IsElevated && rule.Safety != SafetyLevel.InfoOnly)
            {
                status = FindingStatus.NeedsAdmin;
            }
            else
            {
                status = FindingStatus.Available;
            }
        }

        // 7. DefaultSelected.
        bool defaultSelected = rule.DefaultSelected
            && rule.Safety == SafetyLevel.Safe
            && status is FindingStatus.Available or FindingStatus.NeedsAdmin
            && !_policy.ForceDefaultOffRules.Contains(rule.Id)
            && !(status == FindingStatus.NeedsAdmin && _policy.DisableElevation);

        return new Finding
        {
            Rule = rule,
            Status = status,
            BlockReason = blockReason,
            EstimatedBytes = estimate.Bytes,
            Confidence = estimate.Confidence,
            ItemCount = estimate.ItemCount,
            Items = CapItems(estimate.Items, ctx.Scan.Root.Name),
            Profiles = profiles,
            DefaultSelected = defaultSelected,
        };
    }

    private Estimate EstimateRule(RuleDefinition rule, IReadOnlyList<UserProfileInfo> profiles, EvalContext ctx) =>
        rule.Estimate switch
        {
            EstimateSource.Scan => ScanEstimate(rule, profiles, ctx),
            EstimateSource.Api => ApiEstimate(rule, profiles, ctx),
            EstimateSource.Special => SpecialEstimate(rule, profiles, ctx),
            EstimateSource.None => new Estimate(0, SizeConfidence.Unknown, 0, []),
            _ => throw new InvalidOperationException($"Unknown estimate source {rule.Estimate}."),
        };

    private static Finding Simple(RuleDefinition rule, FindingStatus status) => new()
    {
        Rule = rule,
        Status = status,
        EstimatedBytes = 0,
        Confidence = SizeConfidence.Unknown,
        ItemCount = 0,
        Items = [],
        Profiles = [],
        DefaultSelected = false,
    };

    /// <summary>Sorts by size, descending, and caps at 2,000 items with a final "N more items" aggregate (§12.8 step 5).</summary>
    private static IReadOnlyList<FindingItem> CapItems(List<FindingItem> items, string rootPath)
    {
        List<FindingItem> sorted = items.OrderByDescending(item => item.Bytes).ToList();
        if (sorted.Count <= MaxItemsPerFinding)
        {
            return sorted;
        }

        List<FindingItem> capped = sorted.Take(MaxItemsPerFinding).ToList();
        List<FindingItem> rest = sorted.Skip(MaxItemsPerFinding).ToList();
        capped.Add(new FindingItem
        {
            Kind = FindingItemKind.Aggregate,
            Path = rootPath,
            DisplayName = $"{rest.Count} more items",
            Bytes = rest.Sum(item => item.Bytes),
            FileCount = rest.Sum(item => item.FileCount),
        });
        return capped;
    }

    private static bool SignalsPresent(RuleDefinition rule, EnvironmentInfo env)
    {
        foreach (string name in rule.RequiresSignals)
        {
            if (!SignalValue(name, env.Management))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Maps a signal name from rules.json to a ManagementSignals property. Unknown names are false.</summary>
    private static bool SignalValue(string name, ManagementSignals signals) => name switch
    {
        "DomainJoined" => signals.DomainJoined,
        "EntraJoined" => signals.EntraJoined,
        "IntuneEnrolled" => signals.IntuneEnrolled,
        "IntuneManagementExtension" => signals.IntuneManagementExtension,
        "ConfigMgrClient" => signals.ConfigMgrClient,
        "PatchMyPc" => signals.PatchMyPc,
        "WsusConfigured" => signals.WsusConfigured,
        "FsLogixProfiles" => signals.FsLogixProfiles,
        "CitrixVda" => signals.CitrixVda,
        "AzureVirtualDesktop" => signals.AzureVirtualDesktop,
        "Tanium" => signals.Tanium,
        "BigFix" => signals.BigFix,
        _ => false,
    };

    /// <summary>Machine rules have no profiles. User rules use every profile when the rule allows it and the app is
    /// elevated, otherwise only the target (interactive) user.</summary>
    private static IReadOnlyList<UserProfileInfo> SelectProfiles(RuleDefinition rule, EnvironmentInfo env)
    {
        if (rule.Scope == RuleScope.Machine)
        {
            return [];
        }

        if (rule.ProfileMode == ProfileMode.AllProfilesWhenElevated && env.IsElevated)
        {
            return env.Profiles;
        }

        UserProfileInfo? target = env.TargetUserProfile;
        return target is null ? [] : [target];
    }
}
