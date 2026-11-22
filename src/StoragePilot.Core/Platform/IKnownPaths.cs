namespace StoragePilot.Core.Platform;

/// <summary>System and per-profile folder locations. Tests substitute a sandbox implementation.</summary>
public interface IKnownPaths
{
    string SystemDrive { get; }      // "C:\"
    string WinDir { get; }           // "C:\Windows"
    string ProgramData { get; }      // "C:\ProgramData"
    string ProgramFiles { get; }     // "C:\Program Files"
    string ProgramFilesX86 { get; }  // "C:\Program Files (x86)"
    string UsersRoot { get; }        // "C:\Users"
    UserFolders GetUserFolders(UserProfileInfo profile);
}

public sealed record UserFolders(string UserProfile, string LocalAppData, string RoamingAppData, string Downloads, string Temp);
