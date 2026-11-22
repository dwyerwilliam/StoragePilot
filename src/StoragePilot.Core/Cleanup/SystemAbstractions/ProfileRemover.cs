using System.Management;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Read-only WMI query for stale profiles (§15.6.9). Remove arrives in Phase 8.</summary>
public sealed class ProfileRemover : IProfileRemover
{
    private static readonly HashSet<string> SystemSids = new(StringComparer.Ordinal) { "S-1-5-18", "S-1-5-19", "S-1-5-20" };

    private readonly IKnownPaths _paths;
    private readonly Serilog.ILogger _log;

    public ProfileRemover(IKnownPaths paths, Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(log);
        _paths = paths;
        _log = log;
    }

    public IReadOnlyList<RemovableProfile> GetCandidates(int minDaysUnused, IReadOnlySet<string> protectedSids,
                                                         string interactiveSid, string processSid)
    {
        ArgumentNullException.ThrowIfNull(protectedSids);
        var candidates = new List<RemovableProfile>();
        DateTime cutoffUtc = DateTime.UtcNow.AddDays(-minDaysUnused);

        using var searcher = new ManagementObjectSearcher("root\\cimv2",
            "SELECT SID, LocalPath, LastUseTime, Loaded, Special FROM Win32_UserProfile");
        using ManagementObjectCollection profiles = searcher.Get();
        foreach (ManagementObject profile in profiles)
        {
            using (profile)
            {
                RemovableProfile? candidate = ToCandidate(profile, protectedSids, interactiveSid, processSid, cutoffUtc);
                if (candidate is not null)
                {
                    candidates.Add(candidate);
                }
            }
        }

        return candidates;
    }

    /// <summary>Arrives in Phase 8 with the elevated cleanup executor.</summary>
    public void Remove(string sid) => throw new NotSupportedException("Arrives in Phase 8.");

    private RemovableProfile? ToCandidate(ManagementObject profile, IReadOnlySet<string> protectedSids,
                                          string interactiveSid, string processSid, DateTime cutoffUtc)
    {
        string? sid = profile["SID"] as string;
        string? localPath = profile["LocalPath"] as string;
        if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(localPath))
        {
            return null;
        }

        if (profile["Special"] is true || profile["Loaded"] is true)
        {
            return null;
        }

        if (SystemSids.Contains(sid) || sid.EndsWith("-500", StringComparison.Ordinal))
        {
            return null;
        }

        if (PathUtil.PathEquals(sid, interactiveSid) || PathUtil.PathEquals(sid, processSid) || protectedSids.Contains(sid))
        {
            return null;
        }

        string normalizedPath = PathUtil.Normalize(localPath);
        if (!PathUtil.IsStrictlyUnder(normalizedPath, _paths.UsersRoot))
        {
            return null;
        }

        DateTime? lastUseTime = ReadLastUseTime(profile, sid);
        DateTime? ntUserWrite = ReadNtUserWriteTime(normalizedPath);
        DateTime lastUseUtc = Later(lastUseTime, ntUserWrite);
        if (lastUseUtc == DateTime.MinValue)
        {
            return null; // Unknown last use: never offer a profile we cannot date.
        }

        if (lastUseUtc > cutoffUtc)
        {
            return null;
        }

        return new RemovableProfile(sid, Path.GetFileName(normalizedPath), normalizedPath, lastUseUtc);
    }

    private DateTime? ReadLastUseTime(ManagementObject profile, string sid)
    {
        string? text = profile["LastUseTime"] as string;
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        try
        {
            return ManagementDateTimeConverter.ToDateTime(text).ToUniversalTime();
        }
        catch (FormatException ex)
        {
            _log.Warning(ex, "Profile {Sid} has an unreadable LastUseTime. It is skipped.", sid);
            return null;
        }
    }

    private DateTime? ReadNtUserWriteTime(string profilePath)
    {
        string ntUser = Path.Join(profilePath, "NTUSER.DAT");
        try
        {
            DateTime written = File.GetLastWriteTimeUtc(ntUser);
            return written == DateTime.FromFileTimeUtc(0) ? null : written;
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Warning(ex, "Could not read the last write time of {Path}.", ntUser);
            return null;
        }
    }

    private static DateTime Later(DateTime? a, DateTime? b)
    {
        if (a is null)
        {
            return b ?? DateTime.MinValue;
        }

        if (b is null)
        {
            return a.Value;
        }

        return a.Value > b.Value ? a.Value : b.Value;
    }
}
