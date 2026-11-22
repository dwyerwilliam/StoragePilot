using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Tests.Infrastructure;

/// <summary>
/// Test implementation of IKnownPaths. SystemDrive is the real system drive (the guard requires it).
/// Every other location is a folder inside the sandbox, so tests never touch real system folders (G-06).
/// </summary>
public sealed class SandboxKnownPaths : IKnownPaths
{
    private readonly string _root;

    public SandboxKnownPaths(TestSandbox sandbox)
    {
        _root = sandbox.Root;
    }

    public string SystemDrive => PathUtil.SystemDriveRoot;
    public string WinDir => Path.Join(_root, "Windows");
    public string ProgramData => Path.Join(_root, "ProgramData");
    public string ProgramFiles => Path.Join(_root, "Program Files");
    public string ProgramFilesX86 => Path.Join(_root, "Program Files (x86)");
    public string UsersRoot => Path.Join(_root, "Users");

    public UserFolders GetUserFolders(UserProfileInfo profile)
    {
        string userProfile = profile.ProfilePath;
        string localAppData = Path.Join(userProfile, "AppData", "Local");
        string roamingAppData = Path.Join(userProfile, "AppData", "Roaming");
        return new UserFolders(
            userProfile,
            localAppData,
            roamingAppData,
            Path.Join(userProfile, "Downloads"),
            Path.Join(localAppData, "Temp"));
    }
}
