using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Serilog;
using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;
using static StoragePilot.Core.Native.Win32Constants;

namespace StoragePilot.Core.Platform;

/// <summary>Finds the user who is signed in at the console session (spec 10.3). Read-only.</summary>
public sealed class InteractiveUserResolver
{
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private readonly ILogger _log;

    public InteractiveUserResolver(ILogger log)
    {
        _log = log;
    }

    /// <returns>The interactive user, or null when there is none or it cannot be resolved (the caller then uses the process user).</returns>
    public InteractiveUser? Resolve()
    {
        try
        {
            string? userName = QuerySessionString(WTSUserName);
            if (string.IsNullOrEmpty(userName))
            {
                return null;
            }

            string domain = QuerySessionString(WTSDomainName) ?? string.Empty;
            string? sid = TranslateAccountToSid(domain, userName) ?? FindSidByProfileFolder(userName);
            if (sid is null)
            {
                _log.Warning("Could not resolve the SID of the interactive user.");
                return null;
            }

            string? profilePath = ReadProfilePath(sid);
            if (profilePath is null)
            {
                _log.Warning("The interactive user has no ProfileImagePath.");
                return null;
            }

            return new InteractiveUser(domain, userName, sid, profilePath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Could not resolve the interactive user.");
            return null;
        }
    }

    /// <summary>Reads a WTS session string. The buffer is always freed.</summary>
    private static string? QuerySessionString(int infoClass)
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            if (!NativeMethods.WTSQuerySessionInformationW(IntPtr.Zero, WTS_CURRENT_SESSION, infoClass, out buffer, out _))
            {
                return null;
            }

            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                NativeMethods.WTSFreeMemory(buffer);
            }
        }
    }

    private string? TranslateAccountToSid(string domain, string userName)
    {
        try
        {
            string account = string.IsNullOrEmpty(domain) ? userName : $"{domain}\\{userName}";
            return new NTAccount(account).Translate(typeof(SecurityIdentifier)).Value;
        }
        catch (IdentityNotMappedException ex)
        {
            _log.Debug(ex, "The interactive user account is not mapped to a SID.");
            return null;
        }
        catch (SystemException ex)
        {
            _log.Debug(ex, "Could not translate the interactive user account to a SID.");
            return null;
        }
    }

    /// <summary>Fallback: the one ProfileList entry whose folder name equals the user name. Ambiguous matches return null.</summary>
    private string? FindSidByProfileFolder(string userName)
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? list = hklm.OpenSubKey(ProfileListKey, writable: false);
        if (list is null)
        {
            return null;
        }

        var matches = new List<string>();
        foreach (string sid in list.GetSubKeyNames())
        {
            using RegistryKey? key = list.OpenSubKey(sid, writable: false);
            string? imagePath = key?.GetValue("ProfileImagePath") as string;
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                continue;
            }

            string expanded = Environment.ExpandEnvironmentVariables(imagePath).TrimEnd('\\');
            if (string.Equals(Path.GetFileName(expanded), userName, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(sid);
            }
        }

        if (matches.Count == 1)
        {
            return matches[0];
        }

        _log.Warning("Found {Count} profile folders for the interactive user; expected exactly one.", matches.Count);
        return null;
    }

    private static string? ReadProfilePath(string sid)
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = hklm.OpenSubKey($@"{ProfileListKey}\{sid}", writable: false);
        string? imagePath = key?.GetValue("ProfileImagePath") as string;
        return string.IsNullOrWhiteSpace(imagePath) ? null : Environment.ExpandEnvironmentVariables(imagePath);
    }
}
