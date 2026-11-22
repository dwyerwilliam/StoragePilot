using StoragePilot.Core.Model;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Tests.Infrastructure;
using Xunit;

namespace StoragePilot.Core.Tests.Rules;

public sealed class RuleCatalogTests
{
    private static RuleCatalogDocument EmbeddedDocument() =>
        RuleCatalogLoader.ParseDocument(RuleCatalogLoader.ReadEmbeddedJson());

    /// <summary>Returns a copy of the embedded document with one rule replaced by <paramref name="change"/>(rule).</summary>
    private static RuleCatalogDocument WithRule(string id, Func<RuleDefinition, RuleDefinition> change)
    {
        RuleCatalogDocument document = EmbeddedDocument();
        List<RuleDefinition> rules = document.Rules
            .Select(rule => string.Equals(rule.Id, id, StringComparison.Ordinal) ? change(rule) : rule)
            .ToList();
        return document with { Rules = rules };
    }

    private static RuleDefinition WithTargets(RuleDefinition rule, params string[] paths) =>
        rule with { Targets = paths.Select(path => new TargetDefinition { Path = path }).ToList() };

    [Fact]
    public void RuleCatalog_EmbeddedCatalogIsValid()
    {
        RuleCatalog catalog = RuleCatalogLoader.Load();
        IReadOnlyList<string> errors = RuleCatalogValidator.Validate(EmbeddedDocument(), new FakeKnownPaths());

        Assert.Equal(43, catalog.Rules.Count);
        Assert.NotNull(catalog.Find("user.temp"));
        Assert.Empty(errors);
    }

    [Fact]
    public void RuleCatalog_OmittedMembersGetSpecDefaults()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "rules": [
                {
                  "id": "user.minimal",
                  "title": "Minimal",
                  "summary": "Minimal rule.",
                  "description": "Minimal rule.",
                  "whySafe": "Minimal rule.",
                  "consequence": "Minimal rule.",
                  "safety": "Safe",
                  "scope": "User",
                  "category": "CachesTemp",
                  "targets": [ { "path": "{LocalAppData}\\Temp" } ],
                  "action": { "type": "DeleteMatchingFiles" }
                }
              ]
            }
            """;

        RuleCatalog catalog = RuleCatalogLoader.LoadFromJson(json, new FakeKnownPaths());

        RuleDefinition rule = catalog.Find("user.minimal") ?? throw new InvalidOperationException("Rule missing.");
        TargetDefinition target = Assert.Single(rule.Targets);
        Assert.True(target.Recurse);
        Assert.Equal(["*"], target.Include);
        Assert.NotNull(target.Exclude);
        Assert.Empty(target.Exclude);
        Assert.NotNull(target.ExcludeFolders);
        Assert.Empty(target.ExcludeFolders);
        Assert.NotNull(rule.RequiresSignals);
        Assert.Empty(rule.RequiresSignals);
        Assert.NotNull(rule.Preconditions);
        Assert.NotNull(rule.Preconditions.ProcessesNotRunning);
        Assert.Empty(rule.Preconditions.ProcessesNotRunning);
        Assert.NotNull(rule.Action.Parameters);
        Assert.Empty(rule.Action.Parameters);
    }

    [Fact]
    public void Validator_RejectsReviewDefaultSelected()
    {
        RuleCatalogDocument document = WithRule("user.recycle-bin", rule => rule with { DefaultSelected = true });

        IReadOnlyList<string> errors = RuleCatalogValidator.Validate(document, new FakeKnownPaths());

        Assert.Contains(errors, error => error.Contains("user.recycle-bin", StringComparison.Ordinal)
                                         && error.Contains("must not be selected by default", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsUnknownToken()
    {
        RuleCatalogDocument document = WithRule("user.temp", rule => WithTargets(rule, "{Bogus}\\Temp"));

        IReadOnlyList<string> errors = RuleCatalogValidator.Validate(document, new FakeKnownPaths());

        Assert.Contains(errors, error => error.Contains("unknown token '{Bogus}'", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsEarlyWildcard()
    {
        RuleCatalogDocument document = WithRule("machine.windows-temp", rule => WithTargets(rule, "{UsersRoot}\\*"));

        IReadOnlyList<string> errors = RuleCatalogValidator.Validate(document, new FakeKnownPaths());

        Assert.Contains(errors, error => error.Contains("appears too early", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsDeniedRoot()
    {
        RuleCatalogDocument document = WithRule("machine.windows-update-cache", rule => WithTargets(rule, "{WinDir}\\System32"));

        IReadOnlyList<string> errors = RuleCatalogValidator.Validate(document, new FakeKnownPaths());

        Assert.Contains(errors, error => error.Contains("machine.windows-update-cache", StringComparison.Ordinal)
                                         && error.Contains("resolves to protected location", StringComparison.Ordinal));
    }
}
