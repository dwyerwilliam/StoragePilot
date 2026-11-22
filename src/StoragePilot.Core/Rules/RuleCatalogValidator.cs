using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Rules;

/// <summary>Checks a rule catalog before it is used (§12.4). Checks 1-9 are implemented. Returns every error, not only the first.</summary>
public static class RuleCatalogValidator
{
    private static readonly HashSet<string> KnownTokens = new(StringComparer.Ordinal)
    {
        "{SystemDrive}", "{WinDir}", "{ProgramData}", "{ProgramFiles}", "{ProgramFilesX86}", "{UsersRoot}",
        "{UserProfile}", "{LocalAppData}", "{RoamingAppData}", "{Downloads}", "{Temp}", "{OneDrive}",
    };

    /// <summary>Validates the document. <paramref name="paths"/> resolves the targets for the deny list check (check 9).</summary>
    public static IReadOnlyList<string> Validate(RuleCatalogDocument document, IKnownPaths paths)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paths);

        var errors = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (RuleDefinition rule in document.Rules)
        {
            // Check 1: ids are unique and well formed.
            if (!seenIds.Add(rule.Id))
            {
                errors.Add($"Rule id '{rule.Id}' is used more than once.");
            }

            if (!IsValidId(rule.Id))
            {
                errors.Add($"Rule id '{rule.Id}' must match ^(user|machine|info)\\.[a-z0-9-]+$.");
            }

            // Check 2: InfoOnly safety if and only if the InfoOnly action.
            bool infoSafety = rule.Safety == SafetyLevel.InfoOnly;
            bool infoAction = rule.Action.Type == ActionType.InfoOnly;
            if (infoSafety != infoAction)
            {
                errors.Add($"Rule '{rule.Id}': Safety InfoOnly and the InfoOnly action must be used together.");
            }

            // Check 3: Review and Advanced rules are never selected by default.
            if ((rule.Safety == SafetyLevel.Review || rule.Safety == SafetyLevel.Advanced) && rule.DefaultSelected)
            {
                errors.Add($"Rule '{rule.Id}': a {rule.Safety} rule must not be selected by default.");
            }

            // Check 4: scope and user tokens agree.
            foreach (TargetDefinition target in rule.Targets)
            {
                bool usesUser = PathTokenResolver.UsesUserToken(target.Path);
                if (rule.Scope == RuleScope.Machine && usesUser)
                {
                    errors.Add($"Rule '{rule.Id}': a Machine rule must not use a user token in '{target.Path}'.");
                }

                if (rule.Scope == RuleScope.User && !usesUser)
                {
                    errors.Add($"Rule '{rule.Id}': a User rule must use a user token in '{target.Path}'.");
                }
            }

            // Check 5: tokens are known and wildcard placement follows §11.3.
            foreach (TargetDefinition target in rule.Targets)
            {
                CheckTemplate(rule.Id, target.Path, errors);
                CheckWildcards(rule.Id, target, errors);
                foreach (string excluded in target.ExcludeFolders)
                {
                    CheckTokens(rule.Id, excluded, errors);
                }
            }

            // Check 6: item selection matches the action type.
            ItemSelection? expected = ExpectedItemSelection(rule.Action.Type);
            if (expected is { } required && rule.Action.ItemSelection != required)
            {
                errors.Add($"Rule '{rule.Id}': {rule.Action.Type} requires ItemSelection {required}.");
            }

            // Check 7: only RecycleItems may move items to the Recycle Bin.
            if (rule.Action.DeleteMode == DeleteMode.RecycleBin && rule.Action.Type != ActionType.RecycleItems)
            {
                errors.Add($"Rule '{rule.Id}': DeleteMode RecycleBin is allowed only with RecycleItems.");
            }

            // Check 8: required parameters exist and parse.
            CheckParameters(rule, errors);

            // Check 9: file-deleting rules must not point into a protected location.
            if (DeletesFiles(rule.Action.Type))
            {
                CheckDenyList(rule, paths, errors);
            }
        }

        return errors;
    }

    /// <summary>The action types that delete files, so their targets must pass the deny list (check 9).</summary>
    private static bool DeletesFiles(ActionType type) =>
        type is ActionType.DeleteMatchingFiles or ActionType.DeleteItems or ActionType.RecycleItems or ActionType.WindowsUpdateCache;

    /// <summary>Check 9 (§12.4): each target, resolved with a dummy profile, must pass DenyList.IsRootAllowed.
    /// Wildcards are replaced with 'x' first. A target that does not resolve is already reported by check 5.</summary>
    private static void CheckDenyList(RuleDefinition rule, IKnownPaths paths, List<string> errors)
    {
        var dummy = new UserProfileInfo("S-1-5-21-0-0-0-1000", "__validator__", Path.Join(paths.UsersRoot, "__validator__"),
                                        IsInteractiveUser: false, IsProcessUser: false);
        var denyList = new DenyList(paths, [dummy.ProfilePath], []);
        var resolver = new PathTokenResolver(paths, []);

        foreach (TargetDefinition target in rule.Targets)
        {
            string template = target.Path.Replace('*', 'x').Replace('?', 'x');
            IReadOnlyList<string> resolved;
            try
            {
                resolved = resolver.Resolve(template, dummy);
            }
            catch (RuleCatalogException)
            {
                continue;
            }

            foreach (string path in resolved)
            {
                if (!denyList.IsRootAllowed(path))
                {
                    errors.Add($"{rule.Id}: target '{target.Path}' resolves to protected location '{path}'");
                }
            }
        }
    }

    /// <summary>Id must be prefix.name, prefix is user, machine or info, name is [a-z0-9-]+ (checked by a character loop).</summary>
    private static bool IsValidId(string id)
    {
        int dot = id.IndexOf('.');
        if (dot < 0)
        {
            return false;
        }

        string prefix = id.Substring(0, dot);
        if (prefix != "user" && prefix != "machine" && prefix != "info")
        {
            return false;
        }

        if (dot == id.Length - 1)
        {
            return false;
        }

        for (int i = dot + 1; i < id.Length; i++)
        {
            char c = id[i];
            bool allowed = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The item selection the spec requires for an action type, or null when the spec sets no requirement.</summary>
    private static ItemSelection? ExpectedItemSelection(ActionType type) => type switch
    {
        ActionType.DeleteItems or ActionType.RecycleItems or ActionType.OneDriveFreeUpSpace or ActionType.RemoveUserProfiles
            => ItemSelection.PerItem,
        ActionType.DeleteMatchingFiles => ItemSelection.Bulk,
        _ => null,
    };

    private static void CheckTemplate(string ruleId, string template, List<string> errors)
    {
        if (string.IsNullOrEmpty(template))
        {
            errors.Add($"Rule '{ruleId}': a target path is empty.");
            return;
        }

        CheckTokens(ruleId, template, errors);
    }

    /// <summary>Scans the template with a character loop. Every '{' must close, and each token must be known.</summary>
    private static void CheckTokens(string ruleId, string template, List<string> errors)
    {
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c == '}')
            {
                errors.Add($"Rule '{ruleId}': '{template}' has a '}}' without a '{{'.");
                return;
            }

            if (c != '{')
            {
                i++;
                continue;
            }

            int close = template.IndexOf('}', i + 1);
            if (close < 0)
            {
                errors.Add($"Rule '{ruleId}': '{template}' has a '{{' without a closing '}}'.");
                return;
            }

            string token = template.Substring(i, close - i + 1);
            if (!KnownTokens.Contains(token))
            {
                errors.Add($"Rule '{ruleId}': unknown token '{token}' in '{template}'.");
            }

            i = close + 1;
        }
    }

    /// <summary>§11.3: at most 2 wildcard segments; none among segments 1-3 (the token or drive is segment 0);
    /// the final segment may be a wildcard only for Directory targets.</summary>
    private static void CheckWildcards(string ruleId, TargetDefinition target, List<string> errors)
    {
        string[] segments = target.Path.Split('\\');
        var wildcardIndexes = new List<int>();
        for (int i = 0; i < segments.Length; i++)
        {
            if (segments[i].Contains('*') || segments[i].Contains('?'))
            {
                wildcardIndexes.Add(i);
            }
        }

        if (wildcardIndexes.Count == 0)
        {
            return;
        }

        if (wildcardIndexes.Count > 2)
        {
            errors.Add($"Rule '{ruleId}': '{target.Path}' has more than 2 wildcard segments.");
        }

        foreach (int index in wildcardIndexes)
        {
            if (index <= 3)
            {
                errors.Add($"Rule '{ruleId}': wildcard in '{target.Path}' appears too early (segments 1-3 may not be wildcards).");
            }
        }

        if (wildcardIndexes.Contains(segments.Length - 1) && target.Mode != TargetMode.Directory)
        {
            errors.Add($"Rule '{ruleId}': a final wildcard segment in '{target.Path}' requires Directory mode.");
        }
    }

    private static void CheckParameters(RuleDefinition rule, List<string> errors)
    {
        ActionDefinition action = rule.Action;
        switch (action.Type)
        {
            case ActionType.ConfigMgrCache:
                CheckIntParameter(rule.Id, action, "minDaysSinceReference", 1, errors);
                break;
            case ActionType.OneDriveFreeUpSpace:
                CheckIntParameter(rule.Id, action, "minDaysSinceWrite", 1, errors);
                break;
            case ActionType.RemoveUserProfiles:
                CheckIntParameter(rule.Id, action, "minDaysUnused", 30, errors);
                break;
            case ActionType.DiskCleanupHandlers:
                if (!action.Parameters.TryGetValue("handlers", out string? handlers) || string.IsNullOrWhiteSpace(handlers))
                {
                    errors.Add($"Rule '{rule.Id}': DiskCleanupHandlers needs a non-empty 'handlers' parameter.");
                }

                break;
        }
    }

    private static void CheckIntParameter(string ruleId, ActionDefinition action, string name, int minimum, List<string> errors)
    {
        if (!action.Parameters.TryGetValue(name, out string? text))
        {
            errors.Add($"Rule '{ruleId}': {action.Type} needs the '{name}' parameter.");
            return;
        }

        if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value)
            || value < minimum)
        {
            errors.Add($"Rule '{ruleId}': '{name}' must be an integer of at least {minimum}, found '{text}'.");
        }
    }
}
