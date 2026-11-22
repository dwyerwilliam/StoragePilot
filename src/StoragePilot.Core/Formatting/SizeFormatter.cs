using System.Globalization;

namespace StoragePilot.Core.Formatting;

/// <summary>Formats byte counts with binary units and Explorer-style labels (§18.9).</summary>
public static class SizeFormatter
{
    private static readonly string[] ShortUnits = ["KB", "MB", "GB", "TB"];
    private static readonly string[] SpokenUnits = ["kilobytes", "megabytes", "gigabytes", "terabytes"];

    /// <summary>Returns a short label such as "12.4 GB".</summary>
    public static string Format(long bytes) => Build(bytes, ShortUnits, "bytes", speech: false);

    /// <summary>Returns a spoken label such as "12.4 gigabytes".</summary>
    public static string FormatForSpeech(long bytes) => Build(bytes, SpokenUnits, "bytes", speech: true);

    private static string Build(long bytes, string[] units, string byteWord, bool speech)
    {
        if (bytes < 1024)
        {
            string word = speech && bytes == 1 ? "byte" : byteWord;
            return $"{bytes.ToString(CultureInfo.CurrentCulture)} {word}";
        }

        double value = bytes;
        int unit = -1;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        // §18.9: one decimal below 100, no decimals from 100 up.
        string number = value < 100
            ? value.ToString("F1", CultureInfo.CurrentCulture)
            : value.ToString("F0", CultureInfo.CurrentCulture);
        return $"{number} {units[unit]}";
    }
}
