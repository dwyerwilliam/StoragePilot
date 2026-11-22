using System.Globalization;

namespace StoragePilot.Core.Rules;

/// <summary>Applies the user's settings to a catalog rule (§18.6.1). Takes plain values, not UserSettings, because Core
/// cannot reference the App. Returns a new RuleDefinition; the catalog itself is never changed.</summary>
public static class RuleOverrides
{
    private const long MinLargeFileBytes = 100L * 1024 * 1024;      // 100 MB
    private const long MaxLargeFileBytes = 10L * 1024 * 1024 * 1024; // 10 GB

    private const string LargeFilesRuleId = "user.large-files";
    private const string OneDriveRuleId = "user.onedrive-free-up-space";

    /// <summary>Rules whose target MinAgeDays may be raised by the user.</summary>
    private static readonly HashSet<string> MinAgeRuleIds = new(StringComparer.Ordinal)
    {
        "user.temp", "user.downloads-installers", "user.old-outlook-ost",
    };

    /// <param name="rule">The catalog rule.</param>
    /// <param name="minAgeOverrides">Rule id to days. Can only raise a rule's age, never lower it.</param>
    /// <param name="largeFileThresholdBytes">Replaces MinFileBytes for user.large-files, clamped to 100 MB .. 10 GB.</param>
    public static RuleDefinition Apply(RuleDefinition rule, IReadOnlyDictionary<string, int> minAgeOverrides, long largeFileThresholdBytes)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(minAgeOverrides);

        RuleDefinition result = rule;

        if (minAgeOverrides.TryGetValue(rule.Id, out int overrideDays))
        {
            if (rule.Id == OneDriveRuleId)
            {
                result = RaiseOneDriveAge(result, overrideDays);
            }
            else if (MinAgeRuleIds.Contains(rule.Id))
            {
                List<TargetDefinition> targets = result.Targets
                    .Select(target => target with { MinAgeDays = Math.Max(target.MinAgeDays, overrideDays) })
                    .ToList();
                result = result with { Targets = targets };
            }
        }

        if (rule.Id == LargeFilesRuleId)
        {
            long threshold = Math.Clamp(largeFileThresholdBytes, MinLargeFileBytes, MaxLargeFileBytes);
            List<TargetDefinition> targets = result.Targets
                .Select(target => target with { MinFileBytes = threshold })
                .ToList();
            result = result with { Targets = targets };
        }

        return result;
    }

    /// <summary>The OneDrive rule keeps its age in the minDaysSinceWrite action parameter.</summary>
    private static RuleDefinition RaiseOneDriveAge(RuleDefinition rule, int overrideDays)
    {
        var parameters = new Dictionary<string, string>(rule.Action.Parameters, StringComparer.Ordinal);
        if (!parameters.TryGetValue("minDaysSinceWrite", out string? text)
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int catalogDays))
        {
            return rule;
        }

        parameters["minDaysSinceWrite"] = Math.Max(catalogDays, overrideDays).ToString(CultureInfo.InvariantCulture);
        return rule with { Action = rule.Action with { Parameters = parameters } };
    }
}
