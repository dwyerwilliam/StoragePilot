namespace StoragePilot.Core.Safety;

/// <summary>Path helpers. ALL path comparisons in the product go through these methods (G-07).</summary>
public static class PathUtil
{
    /// <summary>"C:\" (from %SystemDrive%).</summary>
    public static string SystemDriveRoot { get; } =
        (System.Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";

    /// <summary>Full path, no trailing backslash except for a drive root ("C:\").</summary>
    public static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = Path.GetFullPath(path);
        if (full.Length > 3 && full.EndsWith('\\'))
        {
            full = full.TrimEnd('\\');
        }

        return full;
    }

    /// <summary>"C:\x" → "\\?\C:\x". Use ONLY for direct Win32 calls.</summary>
    public static string ToLongPathForm(string normalizedPath) =>
        normalizedPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? normalizedPath : @"\\?\" + normalizedPath;

    /// <summary>True if path equals root or is inside it. "C:\Windows" does NOT contain "C:\WindowsApps".</summary>
    public static bool IsSameOrUnder(string path, string root)
    {
        if (path.Length < root.Length) return false;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        if (path.Length == root.Length) return true;
        return root.EndsWith('\\') || path[root.Length] == '\\';
    }

    /// <summary>True if path is inside root and not equal to it.</summary>
    public static bool IsStrictlyUnder(string path, string root) =>
        path.Length > root.Length && IsSameOrUnder(path, root);

    public static string Join(string first, string second) => Path.Join(first, second);

    public static bool PathEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>True if any segment looks like an 8.3 short name (e.g. "PROGRA~1").</summary>
    public static bool ContainsShortNameSegment(string path)
    {
        foreach (string segment in path.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            int tilde = segment.IndexOf('~');
            if (tilde > 0 && tilde < segment.Length - 1 && char.IsAsciiDigit(segment[tilde + 1]) && segment.Length <= 12)
            {
                return true;
            }
        }

        return false;
    }
}
