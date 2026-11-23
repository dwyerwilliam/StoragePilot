using System.Globalization;
using System.IO;

namespace StoragePilot.App.Cli;

/// <summary>Which report files the CLI writes (TECHNICAL_SPEC 21.3).</summary>
public enum ReportFormat { Json, Html, Both }

/// <summary>Parsed command line (TECHNICAL_SPEC 21.3). Parsing is a plain loop: no parsing library.</summary>
public sealed record CliArguments(string? ReportFolder, ReportFormat Format, int? ThresholdPercent, bool Version, bool Clean)
{
    /// <summary>Returns null (and an error text) for unknown arguments, a missing value, a repeated argument,
    /// a non-fully-qualified folder, a format other than json/html/both, or a threshold outside 1-99.</summary>
    public static CliArguments? Parse(string[] args, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);
        error = null;

        string? folder = null;
        ReportFormat format = ReportFormat.Json;
        int? threshold = null;
        bool version = false;
        bool clean = false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i];
            if (!seen.Add(name))
            {
                error = $"The argument {name} is repeated.";
                return null;
            }

            switch (name.ToLowerInvariant())
            {
                case "--report":
                    if (!TryNextValue(args, ref i, name, out string? value, out error))
                    {
                        return null;
                    }

                    if (!Path.IsPathFullyQualified(value!))
                    {
                        error = "The --report folder must be a fully qualified path.";
                        return null;
                    }

                    folder = value;
                    break;

                case "--format":
                    if (!TryNextValue(args, ref i, name, out string? formatValue, out error))
                    {
                        return null;
                    }

                    switch (formatValue!.ToLowerInvariant())
                    {
                        case "json": format = ReportFormat.Json; break;
                        case "html": format = ReportFormat.Html; break;
                        case "both": format = ReportFormat.Both; break;
                        default:
                            error = "The --format value must be json, html or both.";
                            return null;
                    }

                    break;

                case "--threshold-percent":
                    if (!TryNextValue(args, ref i, name, out string? thresholdValue, out error))
                    {
                        return null;
                    }

                    if (!int.TryParse(thresholdValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                        || parsed < 1 || parsed > 99)
                    {
                        error = "The --threshold-percent value must be a whole number from 1 to 99.";
                        return null;
                    }

                    threshold = parsed;
                    break;

                case "--version":
                    version = true;
                    break;

                case "--clean":
                    clean = true;
                    break;

                default:
                    error = $"Unknown argument {name}.";
                    return null;
            }
        }

        if (folder is null && threshold is null && !version && !clean)
        {
            error = "Nothing to do. Use --report, --threshold-percent or --version.";
            return null;
        }

        return new CliArguments(folder, format, threshold, version, clean);
    }

    private static bool TryNextValue(string[] args, ref int index, string name, out string? value, out string? error)
    {
        if (index + 1 >= args.Length)
        {
            value = null;
            error = $"The argument {name} needs a value.";
            return false;
        }

        index++;
        value = args[index];
        error = null;
        return true;
    }
}
