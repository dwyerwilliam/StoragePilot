namespace StoragePilot.Core.Rules;

/// <summary>Immutable list of validated rules, in catalog order (§12.3).</summary>
public sealed class RuleCatalog
{
    private readonly Dictionary<string, RuleDefinition> _byId;

    public RuleCatalog(IReadOnlyList<RuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Rules = rules;
        _byId = new Dictionary<string, RuleDefinition>(rules.Count, StringComparer.OrdinalIgnoreCase);
        foreach (RuleDefinition rule in rules)
        {
            _byId.TryAdd(rule.Id, rule);
        }
    }

    public IReadOnlyList<RuleDefinition> Rules { get; }

    public RuleDefinition? Find(string id) => _byId.TryGetValue(id, out RuleDefinition? rule) ? rule : null;
}
