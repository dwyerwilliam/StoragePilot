using System.Collections.Concurrent;
using System.IO;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;

namespace StoragePilot.Core.Safety;

/// <summary>The single decision point for deletion (TECHNICAL_SPEC 14.4). Every deleter asks it first.
/// One instance lives for one cleanup session, because its link cache is per session.</summary>
public sealed class PathSafetyGuard
{
    private const string ReportOnlyReason = "Cleaning is turned off by your organization";
    private const string OneDriveManualWarning =
        "This file is in OneDrive. Deleting it removes it from OneDrive on all your devices. To save space without deleting, use 'Free up space' instead.";
    private const string AppDataManualWarning =
        "This is app data. The app that owns it may lose its settings or data, or stop working until you reinstall it. You can restore it from the Recycle Bin.";
    private static readonly string[] AppDataChildren = ["Local", "Roaming", "LocalLow"];

    private readonly DenyList _denyList;
    private readonly PolicySettings _policy;
    private readonly IReadOnlyList<string> _exclusions;
    private readonly Serilog.ILogger _log;
    private readonly ConcurrentDictionary<string, bool> _verifiedDirectories = new(StringComparer.OrdinalIgnoreCase);

    public PathSafetyGuard(DenyList denyList, PolicySettings policy, IReadOnlyList<string> userExclusions, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(denyList);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(userExclusions);
        ArgumentNullException.ThrowIfNull(log);
        _denyList = denyList;
        _policy = policy;
        _log = log;
        _exclusions = userExclusions.Concat(policy.ExcludedPaths)
            .Select(TryNormalize)
            .OfType<string>()
            .ToList();
    }

    /// <summary>Automatic (rule-based) deletion: steps 1-14 of 14.4, in this order.</summary>
    public SafetyVerdict CheckDelete(string fullPath, IReadOnlyList<string> allowedRoots, DeleteIntent intent)
    {
        ArgumentNullException.ThrowIfNull(allowedRoots);

        SafetyVerdict? common = CheckCommon(fullPath, includeOneDriveRoots: true, out string normalized);
        if (common is { } commonDenial)
        {
            return Refuse(fullPath, commonDenial, warn: false);
        }

        // Step 10: an allowed root must contain the path.
        List<string> matchingRoots = MatchingRoots(normalized, allowedRoots, intent);
        if (matchingRoots.Count == 0)
        {
            return Refuse(fullPath, SafetyVerdict.Deny("Outside the cleanup location"), warn: false);
        }

        // Step 11: protected prefixes without an exception.
        if (_denyList.IsProtectedWithoutException(normalized))
        {
            return Refuse(fullPath, SafetyVerdict.Deny("Protected location"), warn: false);
        }

        // Step 12: user or policy exclusions.
        if (IsExcluded(normalized))
        {
            return Refuse(fullPath, SafetyVerdict.Deny("Excluded"), warn: false);
        }

        // Step 13: no links on the way, and the target is not a link.
        SafetyVerdict? linkDenial = CheckLinks(normalized, matchingRoots);
        if (linkDenial is { } linked)
        {
            return Refuse(fullPath, linked, warn: false);
        }

        // Step 14.
        return SafetyVerdict.Allow();
    }

    /// <summary>Explore's manual Move to Recycle Bin (14.6). Returns a warning to show when the file is in OneDrive.</summary>
    public SafetyVerdict CheckManualRecycle(string fullPath, EnvironmentInfo env, out string? warning)
    {
        ArgumentNullException.ThrowIfNull(env);
        warning = null;

        SafetyVerdict? common = CheckCommon(fullPath, includeOneDriveRoots: false, out string normalized);
        if (common is { } commonDenial)
        {
            return Refuse(fullPath, commonDenial, warn: true);
        }

        string? topLevel = TopLevelFolder(normalized);
        if (topLevel is null)
        {
            return Refuse(fullPath, SafetyVerdict.Deny("Protected location"), warn: true);
        }

        // Location rule A (inside a user profile; inside AppData only under Local, Roaming or LocalLow) or rule B (under a
        // custom top-level folder).
        bool insideUserFiles = IsInsideUserFiles(normalized, env, out bool insideAppData);
        bool insideCustomFolder = !_denyList.IsProtectedRootFolder(topLevel)
                                  && !_denyList.IsProtectedWithoutException(topLevel)
                                  && !_denyList.IsAbsolutelyDenied(topLevel, includeOneDriveRoots: false);
        if (!insideUserFiles && !insideCustomFolder)
        {
            return Refuse(fullPath, SafetyVerdict.Deny("Protected location"), warn: true);
        }

        if (IsExcluded(normalized))
        {
            return Refuse(fullPath, SafetyVerdict.Deny("Excluded"), warn: true);
        }

        SafetyVerdict? linkDenial = CheckLinks(normalized, [topLevel]);
        if (linkDenial is { } linked)
        {
            return Refuse(fullPath, linked, warn: true);
        }

        var warnings = new List<string>();
        if (insideAppData)
        {
            warnings.Add(AppDataManualWarning);
        }

        if (env.OneDriveAccounts.Any(account => TryNormalize(account.UserFolder) is { } folder
                                                && PathUtil.IsSameOrUnder(normalized, folder)))
        {
            warnings.Add(OneDriveManualWarning);
        }

        warning = warnings.Count == 0 ? null : string.Join(System.Environment.NewLine + System.Environment.NewLine, warnings);
        return SafetyVerdict.Allow();
    }

    /// <summary>Executors check each live rule root with this before use (15.5 step 3). Internal: it is not part of the
    /// public guard contract.</summary>
    internal bool IsRootAllowed(string normalizedRoot) => _denyList.IsRootAllowed(normalizedRoot);

    /// <summary>Steps 1-9 of 14.4 (report-only, shape, system drive, protected names, absolute deny). Returns a denial, or null
    /// when the path passes. normalized is set once the path has been normalized.</summary>
    private SafetyVerdict? CheckCommon(string fullPath, bool includeOneDriveRoots, out string normalized)
    {
        normalized = string.Empty;

        // Step 1.
        if (_policy.ReportOnly)
        {
            return SafetyVerdict.Deny(ReportOnlyReason);
        }

        // Step 2.
        if (string.IsNullOrEmpty(fullPath) || !Path.IsPathFullyQualified(fullPath))
        {
            return SafetyVerdict.Deny("Not a full path");
        }

        // Step 3.
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return SafetyVerdict.Deny("Unsupported path form");
        }

        // Step 4.
        if (fullPath.IndexOf(':', 2) >= 0)
        {
            return SafetyVerdict.Deny("Alternate data streams are not allowed");
        }

        // Step 5.
        if (PathUtil.ContainsShortNameSegment(fullPath))
        {
            return SafetyVerdict.Deny("Short (8.3) path names are not allowed");
        }

        // Step 6.
        string? full = TryNormalize(fullPath);
        if (full is null)
        {
            return SafetyVerdict.Deny("Not a full path");
        }

        normalized = full;
        if (!PathUtil.PathEquals(normalized, fullPath.TrimEnd('\\')))
        {
            return SafetyVerdict.Deny("Path is not normalized");
        }

        // Step 7.
        if (!PathUtil.IsStrictlyUnder(normalized, PathUtil.SystemDriveRoot))
        {
            return SafetyVerdict.Deny("Not on the system drive");
        }

        // Step 8.
        if (_denyList.IsProtectedFileName(Path.GetFileName(normalized)))
        {
            return SafetyVerdict.Deny("Protected file");
        }

        // Step 9.
        if (_denyList.IsAbsolutelyDenied(normalized, includeOneDriveRoots))
        {
            return SafetyVerdict.Deny("Protected system location");
        }

        return null;
    }

    /// <summary>Roots that contain the path. FileUnderRoot and EmptyDirectoryUnderRoot need a strictly deeper path;
    /// ExactFile and WholeFolderRoot also accept the root itself.</summary>
    private static List<string> MatchingRoots(string normalized, IReadOnlyList<string> allowedRoots, DeleteIntent intent)
    {
        bool rootItselfAllowed = intent is DeleteIntent.ExactFile or DeleteIntent.WholeFolderRoot;
        var matches = new List<string>();
        foreach (string candidate in allowedRoots)
        {
            string? root = TryNormalize(candidate);
            if (root is null)
            {
                continue;
            }

            bool contains = rootItselfAllowed
                ? PathUtil.IsSameOrUnder(normalized, root)
                : PathUtil.IsStrictlyUnder(normalized, root);
            if (contains)
            {
                matches.Add(root);
            }
        }

        return matches;
    }

    /// <summary>Step 13. Every directory from each root (inclusive) down to the parent must not be a link, and the target
    /// itself must not be a link. Verified directories are cached for the life of this guard.</summary>
    private SafetyVerdict? CheckLinks(string normalized, IReadOnlyList<string> roots)
    {
        foreach (string root in roots)
        {
            foreach (string directory in DirectoriesFromRootToParent(normalized, root))
            {
                if (_verifiedDirectories.ContainsKey(directory))
                {
                    continue;
                }

                PathKind kind = Classify(directory);
                if (kind == PathKind.Link)
                {
                    return SafetyVerdict.Deny("Path goes through a link");
                }

                if (kind == PathKind.Plain)
                {
                    _verifiedDirectories.TryAdd(directory, true);
                }
            }
        }

        return Classify(normalized) == PathKind.Link ? SafetyVerdict.Deny("Links are never deleted") : null;
    }

    /// <summary>The parent of the path, up to and including root. Empty when the path is not strictly under root.</summary>
    private static List<string> DirectoriesFromRootToParent(string normalized, string root)
    {
        var directories = new List<string>();
        string? current = Path.GetDirectoryName(normalized);
        while (current is not null && PathUtil.IsSameOrUnder(current, root))
        {
            directories.Add(current);
            if (PathUtil.PathEquals(current, root))
            {
                break;
            }

            current = Path.GetDirectoryName(current);
        }

        return directories;
    }

    private PathKind Classify(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) != 0 ? PathKind.Link : PathKind.Plain;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return PathKind.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fail safe, as TargetExpander does: unreadable attributes count as a link.
            _log.Warning(ex, "Could not read the attributes of {Path}. It is treated as a link.", path);
            return PathKind.Link;
        }
    }

    private bool IsExcluded(string normalized) =>
        _exclusions.Any(exclusion => PathUtil.IsSameOrUnder(normalized, exclusion));

    /// <summary>Location rule A of 14.6: strictly inside a user profile (the interactive user, or any profile when elevated).
    /// Inside that profile's AppData, only paths strictly under AppData\Local, AppData\Roaming or AppData\LocalLow qualify
    /// (insideAppData is then true), and never a protected Windows or Packages area (list B without a list C exception).
    /// The absolute deny entries (credentials, keys, Office, OneDrive) were already refused by steps 1-9.</summary>
    private bool IsInsideUserFiles(string normalized, EnvironmentInfo env, out bool insideAppData)
    {
        insideAppData = false;
        foreach (UserProfileInfo profile in env.Profiles)
        {
            if (!profile.IsInteractiveUser && !env.IsElevated)
            {
                continue;
            }

            string? profilePath = TryNormalize(profile.ProfilePath);
            if (profilePath is null || !PathUtil.IsStrictlyUnder(normalized, profilePath))
            {
                continue;
            }

            string appData = PathUtil.Join(profilePath, "AppData");
            if (!PathUtil.IsSameOrUnder(normalized, appData))
            {
                return true;
            }

            // The Temp folder itself stays: apps expect %TEMP% to exist and Windows does not recreate it. Its contents may go.
            bool isTempFolder = PathUtil.PathEquals(normalized, PathUtil.Join(PathUtil.Join(appData, "Local"), "Temp"));
            bool underAppDataChild = AppDataChildren.Any(child => PathUtil.IsStrictlyUnder(normalized, PathUtil.Join(appData, child)));
            if (!underAppDataChild || isTempFolder || _denyList.IsProtectedWithoutException(normalized))
            {
                continue;
            }

            insideAppData = true;
            return true;
        }

        return false;
    }

    /// <summary>The direct child of the system drive that contains the path (for example C:\Temp), or null.</summary>
    private static string? TopLevelFolder(string normalized)
    {
        string root = PathUtil.SystemDriveRoot;
        if (!PathUtil.IsStrictlyUnder(normalized, root))
        {
            return null;
        }

        int start = root.Length;
        int end = normalized.IndexOf('\\', start);
        string name = end < 0 ? normalized.Substring(start) : normalized.Substring(start, end - start);
        return PathUtil.Join(root, name);
    }

    private SafetyVerdict Refuse(string path, SafetyVerdict denial, bool warn)
    {
        if (warn)
        {
            _log.Warning("Guard refused {Path}: {Reason}", path, denial.Reason);
        }
        else
        {
            _log.Debug("Guard refused {Path}: {Reason}", path, denial.Reason);
        }

        return denial;
    }

    /// <summary>Normalizes a fully qualified path. Returns null for anything that cannot be normalized.</summary>
    private static string? TryNormalize(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            return null;
        }

        try
        {
            return PathUtil.Normalize(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private enum PathKind { Missing, Plain, Link }
}
