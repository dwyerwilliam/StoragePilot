using System.Runtime.InteropServices;
using Microsoft.Win32;
using StoragePilot.Core.Native;
using StoragePilot.Core.Safety;
using Serilog;

namespace StoragePilot.Core.Platform;

/// <summary>Real Windows folder locations. Read-only (spec 10.5).</summary>
public sealed class SystemKnownPaths : IKnownPaths
{
    private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    /// <summary>FOLDERID_Downloads.</summary>
    private static readonly Guid FolderIdDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    private readonly ILogger _log;

    public SystemKnownPaths(ILogger log)
    {
        _log = log;
        SystemDrive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";
        WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        ProgramFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        UsersRoot = ReadUsersRoot();
    }

    public string SystemDrive { get; }
    public string WinDir { get; }
    public string ProgramData { get; }
    public string ProgramFiles { get; }
    public string ProgramFilesX86 { get; }
    public string UsersRoot { get; }

    public UserFolders GetUserFolders(UserProfileInfo profile)
    {
        string userProfile = profile.ProfilePath;
        string localAppData = Path.Join(userProfile, "AppData", "Local");
        string roamingAppData = Path.Join(userProfile, "AppData", "Roaming");
        string temp = Path.Join(localAppData, "Temp");

        string downloads = Path.Join(userProfile, "Downloads");
        if (profile.IsProcessUser && profile.IsInteractiveUser)
        {
            downloads = GetKnownDownloadsOrDefault(downloads);
        }

        return new UserFolders(userProfile, localAppData, roamingAppData, downloads, temp);
    }

    /// <summary>Reads ProfilesDirectory (64-bit view, read-only). Falls back to %SystemDrive%\Users.</summary>
    private string ReadUsersRoot()
    {
        string fallback = Path.Join(SystemDrive, "Users");
        try
        {
            using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? key = hklm.OpenSubKey(ProfileListKey, writable: false);
            string? value = key?.GetValue("ProfilesDirectory") as string;
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }

            return PathUtil.Normalize(Environment.ExpandEnvironmentVariables(value));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Could not read ProfilesDirectory; using {Fallback}", fallback);
            return fallback;
        }
    }

    /// <summary>Asks the shell for the real Downloads folder (it can be redirected). Falls back to the default path.</summary>
    private string GetKnownDownloadsOrDefault(string fallback)
    {
        IntPtr pathPointer = IntPtr.Zero;
        try
        {
            int hresult = NativeMethods.SHGetKnownFolderPath(in FolderIdDownloads, 0, IntPtr.Zero, out pathPointer);
            if (hresult != 0 || pathPointer == IntPtr.Zero)
            {
                _log.Warning("SHGetKnownFolderPath(Downloads) returned HRESULT {HResult}; using {Fallback}", hresult, fallback);
                return fallback;
            }

            string? path = Marshal.PtrToStringUni(pathPointer);
            return string.IsNullOrWhiteSpace(path) ? fallback : PathUtil.Normalize(path);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "SHGetKnownFolderPath(Downloads) failed; using {Fallback}", fallback);
            return fallback;
        }
        finally
        {
            if (pathPointer != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(pathPointer);
            }
        }
    }
}
