using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Policy;

/// <summary>Converts raw policy values into PolicySettings (TECHNICAL_SPEC 19.2). Each value is handled on its own: a wrong
/// type or an out-of-range value is logged as a Warning and the default is used. Policy never weakens safety (FR-POL-04).</summary>
public static class PolicyReader
{
    private const string DefaultHelpdeskName = "your IT team";
    private const int DefaultLowPercent = 15;
    private const int DefaultCriticalPercent = 5;

    public static PolicySettings Read(IPolicySource source, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(log);

        var raw = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        object? Value(string name)
        {
            object? value;
            try
            {
                value = source.GetValue(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // An unreadable policy value must not stop the app or the CLI from starting: warn and use the default.
                log.Warning(ex, "The policy value {Name} could not be read. Its default is used.", name);
                return null;
            }

            if (value is not null)
            {
                raw[name] = value;
            }

            return value;
        }

        bool reportOnly = Flag(Value("ReportOnly"), "ReportOnly", false, log);
        bool disableElevation = Flag(Value("DisableElevation"), "DisableElevation", false, log);
        IReadOnlySet<string> disabledRules = RuleSet(Value("DisabledRules"), "DisabledRules", log);
        IReadOnlySet<string> forceDefaultOffRules = RuleSet(Value("ForceDefaultOffRules"), "ForceDefaultOffRules", log);
        string helpdeskName = Text(Value("HelpdeskName"), "HelpdeskName", 1, 80, log) ?? DefaultHelpdeskName;
        string? helpdeskUrl = HttpsUrl(Value("HelpdeskUrl"), log);
        string? helpdeskPhone = Text(Value("HelpdeskPhone"), "HelpdeskPhone", 1, 40, log);

        int low = Ranged(Value("LowSpaceWarningPercent"), "LowSpaceWarningPercent", 1, 50, log) ?? DefaultLowPercent;
        int critical = Ranged(Value("CriticalSpacePercent"), "CriticalSpacePercent", 1, 49, log) ?? DefaultCriticalPercent;
        if (critical >= low)
        {
            log.Warning("CriticalSpacePercent must be below LowSpaceWarningPercent. Both thresholds use their defaults.");
            low = DefaultLowPercent;
            critical = DefaultCriticalPercent;
        }

        int? staleProfileDays = Ranged(Value("StaleProfileDays"), "StaleProfileDays", 30, 3650, log);
        IReadOnlyList<string> protectedProfiles = MultiText(Value("ProtectedProfiles"), "ProtectedProfiles", log)
                                                  ?? Array.Empty<string>();
        int? configMgrCacheMinDays = Ranged(Value("ConfigMgrCacheMinDays"), "ConfigMgrCacheMinDays", 1, 365, log);
        IReadOnlyList<string> excludedPaths = ExcludedPaths(Value("ExcludedPaths"), log);
        bool machineAuditEnabled = Flag(Value("MachineAuditEnabled"), "MachineAuditEnabled", true, log);
        bool allowCliClean = Flag(Value("AllowCliClean"), "AllowCliClean", false, log);
        string? customRulesFile = Text(Value("CustomRulesFile"), "CustomRulesFile", 1, 260, log);

        log.Information("Storage Pilot policy read. Values set: {Values}", Describe(raw));

        return new PolicySettings
        {
            ReportOnly = reportOnly,
            DisableElevation = disableElevation,
            DisabledRules = disabledRules,
            ForceDefaultOffRules = forceDefaultOffRules,
            HelpdeskName = helpdeskName,
            HelpdeskUrl = helpdeskUrl,
            HelpdeskPhone = helpdeskPhone,
            LowSpaceWarningPercent = low,
            CriticalSpacePercent = critical,
            StaleProfileDays = staleProfileDays,
            ProtectedProfiles = protectedProfiles,
            ConfigMgrCacheMinDays = configMgrCacheMinDays,
            ExcludedPaths = excludedPaths,
            MachineAuditEnabled = machineAuditEnabled,
            AllowCliClean = allowCliClean,
            CustomRulesFile = customRulesFile,
            IsManaged = raw.Count > 0,
        };
    }

    /// <summary>A 0/1 DWORD. Missing gives the default.</summary>
    private static bool Flag(object? raw, string name, bool fallback, Serilog.ILogger log)
    {
        if (raw is null)
        {
            return fallback;
        }

        if (raw is int value && value is 0 or 1)
        {
            return value == 1;
        }

        log.Warning("Policy value {Name} must be 0 or 1. The default is used.", name);
        return fallback;
    }

    /// <summary>A DWORD inside an inclusive range. Missing or invalid gives null, so the caller picks the default.</summary>
    private static int? Ranged(object? raw, string name, int min, int max, Serilog.ILogger log)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is int value && value >= min && value <= max)
        {
            return value;
        }

        log.Warning("Policy value {Name} must be a number from {Min} to {Max}. The default is used.", name, min, max);
        return null;
    }

    /// <summary>An SZ value, trimmed, with a length range. Missing or invalid gives null.</summary>
    private static string? Text(object? raw, string name, int minLength, int maxLength, Serilog.ILogger log)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is string text)
        {
            string trimmed = text.Trim();
            if (trimmed.Length >= minLength && trimmed.Length <= maxLength)
            {
                return trimmed;
            }
        }

        log.Warning("Policy value {Name} must be text of {Min} to {Max} characters. The default is used.", name, minLength, maxLength);
        return null;
    }

    /// <summary>An absolute https:// address, or null (ignored).</summary>
    private static string? HttpsUrl(object? raw, Serilog.ILogger log)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is string text && Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            return uri.AbsoluteUri;
        }

        log.Warning("Policy value HelpdeskUrl must be an absolute https:// address. It is ignored.");
        return null;
    }

    /// <summary>A MULTI_SZ value. Empty and whitespace entries are dropped. Missing or of the wrong type gives null.</summary>
    private static IReadOnlyList<string>? MultiText(object? raw, string name, Serilog.ILogger log)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is string[] items)
        {
            return items.Select(item => item.Trim()).Where(item => item.Length > 0).ToList();
        }

        log.Warning("Policy value {Name} must be a multi-line list. The default is used.", name);
        return null;
    }

    /// <summary>Rule ids, case-insensitive.</summary>
    private static IReadOnlySet<string> RuleSet(object? raw, string name, Serilog.ILogger log) =>
        new HashSet<string>(MultiText(raw, name, log) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Each entry is expanded and must then be fully qualified. Stored normalized. Other entries are dropped.</summary>
    private static IReadOnlyList<string> ExcludedPaths(object? raw, Serilog.ILogger log)
    {
        var result = new List<string>();
        foreach (string entry in MultiText(raw, "ExcludedPaths", log) ?? Array.Empty<string>())
        {
            string expanded = System.Environment.ExpandEnvironmentVariables(entry);
            if (!Path.IsPathFullyQualified(expanded))
            {
                log.Warning("An ExcludedPaths entry is not a full path. It is ignored.");
                continue;
            }

            try
            {
                result.Add(PathUtil.Normalize(expanded));
            }
            catch (ArgumentException ex)
            {
                log.Warning(ex, "An ExcludedPaths entry is not a valid path. It is ignored.");
            }
        }

        return result;
    }

    /// <summary>The values that were set, for the support log. The helpdesk phone number is never logged.</summary>
    private static string Describe(Dictionary<string, object> raw)
    {
        string text = string.Join(", ", raw
            .Where(pair => !string.Equals(pair.Key, "HelpdeskPhone", StringComparison.OrdinalIgnoreCase))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value is string[] items
                ? $"{pair.Key}=[{string.Join("; ", items)}]"
                : $"{pair.Key}={pair.Value}"));
        return text.Length == 0 ? "none" : text;
    }
}
