using System.IO.Enumeration;
using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Rules;

/// <summary>Decides whether one file matches a rule target's include, exclude, age, size and attribute rules (§12.5).
/// All conditions must hold. Matching uses FileSystemName.MatchesSimpleExpression only (§11.3, never Regex).</summary>
public sealed class FileFilter
{
    private const uint FileAttributeOffline = 0x1000;
    private const uint FileAttributeRecallOnDataAccess = 0x400000;

    private readonly TargetDefinition _target;
    private readonly IReadOnlyList<string> _resolvedExcludeFolders;
    private readonly IReadOnlyList<string> _userExclusions;
    private readonly long _oldestAllowedFileTime;

    public FileFilter(TargetDefinition target, IReadOnlyList<string> resolvedExcludeFolders,
                      IReadOnlyList<string> userExclusions, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(resolvedExcludeFolders);
        ArgumentNullException.ThrowIfNull(userExclusions);
        _target = target;
        _resolvedExcludeFolders = resolvedExcludeFolders;
        _userExclusions = userExclusions;
        _oldestAllowedFileTime = nowUtc.AddDays(-target.MinAgeDays).ToFileTimeUtc();
    }

    public bool Matches(string fullPath, string fileName, long allocated, long creationFileTime,
                        long lastWriteFileTime, uint attributes)
    {
        // 1. Name patterns.
        if (!AnyPatternMatches(_target.Include, fileName) || AnyPatternMatches(_target.Exclude, fileName))
        {
            return false;
        }

        // 2. Age: the newer of creation and last write (installers often extract files with old modified dates).
        //    Unknown times (both 0) match only when no minimum age is set.
        long newest = Math.Max(creationFileTime, lastWriteFileTime);
        if (newest == 0)
        {
            if (_target.MinAgeDays != 0)
            {
                return false;
            }
        }
        else if (newest > _oldestAllowedFileTime)
        {
            return false;
        }

        // 3. Size on disk.
        if (allocated < _target.MinFileBytes)
        {
            return false;
        }

        // 4. Never reparse points, and never online-only files (reading them would download them).
        if ((attributes & Win32Constants.FILE_ATTRIBUTE_REPARSE_POINT) != 0
            || (attributes & FileAttributeOffline) != 0
            || (attributes & FileAttributeRecallOnDataAccess) != 0)
        {
            return false;
        }

        // 5. Not under an excluded folder, either from the rule or from the user.
        foreach (string folder in _resolvedExcludeFolders)
        {
            if (PathUtil.IsSameOrUnder(fullPath, folder))
            {
                return false;
            }
        }

        foreach (string folder in _userExclusions)
        {
            if (PathUtil.IsSameOrUnder(fullPath, folder))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when at least one pattern matches the file name (case-insensitive).</summary>
    private static bool AnyPatternMatches(IReadOnlyList<string> patterns, string fileName)
    {
        foreach (string pattern in patterns)
        {
            if (FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }
}
