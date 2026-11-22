namespace StoragePilot.Core.Formatting;

public static class TextShortener
{
    /// <summary>"C:\Users\dana\AppData\…\Teams\Cache" style: keeps the start and the end, "…" in the middle, total length = maxChars.</summary>
    public static string MiddleEllipsis(string text, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(maxChars);

        if (text.Length <= maxChars)
        {
            return text;
        }

        if (maxChars < 5)
        {
            return text[..maxChars];
        }

        int start = (maxChars - 1) / 2;
        int end = maxChars - 1 - start;
        return text.Substring(0, start) + "…" + text.Substring(text.Length - end);
    }
}
