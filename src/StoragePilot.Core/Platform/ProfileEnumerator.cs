using System.Security.Principal;
using Microsoft.Win32;
using Serilog;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Platform;

/// <summary>Lists user profiles from the ProfileList registry key (spec 10.4). Read-only.</summary>
public sealed class ProfileEnumerator
{
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private readonly IKnownPaths _paths;
    private readonly ILogger _log;

    public ProfileEnumerator(IKnownPaths paths, ILogger log)
    {
        _paths = paths;
        _log = log;
    }

    /// <summary>
    /// Not elevated: returns only the process user's profile. Elevated: returns all profiles under UsersRoot.
    /// The interactive user and the process user are marked on the returned records.
    /// </summary>
    public IReadOnlyList<UserProfileInfo> GetProfiles(bool isElevated, string processUserSid, InteractiveUser? interactiveUser)
    {
        var profiles = new List<UserProfileInfo>();
        try
        {
            using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? list = hklm.OpenSubKey(ProfileListKey, writable: false);
            if (list is null)
            {
                _log.Warning("The ProfileList registry key is missing.");
                return profiles;
            }

            string usersRoot = PathUtil.Normalize(_paths.UsersRoot);
            foreach (string sid in list.GetSubKeyNames())
            {
                UserProfileInfo? profile = TryReadProfile(list, sid, usersRoot, processUserSid, interactiveUser);
                if (profile is not null)
                {
                    profiles.Add(profile);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Could not enumerate the user profiles.");
        }

        if (!isElevated)
        {
            // Without elevation we only ever see the signed-in user's own profile.
            profiles = profiles.Where(p => p.IsProcessUser).ToList();
        }

        return profiles;
    }

    private UserProfileInfo? TryReadProfile(RegistryKey list, string sid, string usersRoot,
                                            string processUserSid, InteractiveUser? interactiveUser)
    {
        try
        {
            if (sid is "S-1-5-18" or "S-1-5-19" or "S-1-5-20" || sid.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            using RegistryKey? key = list.OpenSubKey(sid, writable: false);
            string? imagePath = key?.GetValue("ProfileImagePath") as string;
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return null;
            }

            string profilePath = PathUtil.Normalize(Environment.ExpandEnvironmentVariables(imagePath));
            if (!PathUtil.IsStrictlyUnder(profilePath, usersRoot) || !Directory.Exists(profilePath))
            {
                return null;
            }

            bool isProcessUser = string.Equals(sid, processUserSid, StringComparison.OrdinalIgnoreCase);
            bool isInteractiveUser = interactiveUser is not null
                && string.Equals(sid, interactiveUser.Sid, StringComparison.OrdinalIgnoreCase);

            return new UserProfileInfo(sid, ResolveAccountName(sid, Path.GetFileName(profilePath)),
                                       profilePath, isInteractiveUser, isProcessUser);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Skipped a profile entry while enumerating profiles.");
            return null;
        }
    }

    /// <summary>Account name from the SID. Falls back to the folder name when the SID cannot be translated.</summary>
    private string ResolveAccountName(string sid, string folderName)
    {
        try
        {
            return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
        }
        catch (SystemException ex)
        {
            _log.Debug(ex, "Could not translate a profile SID; using the folder name.");
            return folderName;
        }
    }
}
