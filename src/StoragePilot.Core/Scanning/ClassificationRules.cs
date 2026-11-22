using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Scanning;

/// <summary>Path-to-category map built before classification (spec 9.2). Immutable after Create.</summary>
internal sealed class ClassificationRules
{
    private readonly Dictionary<string, Category> _map;

    private ClassificationRules(string systemDrive, string usersRoot, Dictionary<string, Category> map)
    {
        SystemDrive = systemDrive;
        UsersRoot = usersRoot;
        _map = map;
    }

    /// <summary>paths.SystemDrive, normalized. Used for the pagefile override (spec 9.2.4).</summary>
    public string SystemDrive { get; }

    /// <summary>paths.UsersRoot, normalized. Used for the name rules (spec 9.1 step 3).</summary>
    public string UsersRoot { get; }

    /// <summary>Path map lookup. The key must already be a normalized full path.</summary>
    public bool TryGetMappedCategory(string fullPath, out Category category) => _map.TryGetValue(fullPath, out category);

    public static ClassificationRules Create(IKnownPaths paths, IEnumerable<string> profileFolderPaths,
                                             IEnumerable<string> oneDriveRoots)
    {
        var map = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
        string systemDrive = PathUtil.Normalize(paths.SystemDrive);
        string usersRoot = PathUtil.Normalize(paths.UsersRoot);
        string winDir = PathUtil.Normalize(paths.WinDir);
        string programData = PathUtil.Normalize(paths.ProgramData);
        string programFilesX86 = PathUtil.Normalize(paths.ProgramFilesX86);

        void Add(string path, Category category) => map[PathUtil.Normalize(path)] = category;

        // 9.2.1 Absolute path map.
        Add(winDir, Category.WindowsSystem);
        Add(Path.Join(winDir, "Temp"), Category.CachesTemp);
        Add(Path.Join(winDir, "Logs"), Category.CachesTemp);
        Add(Path.Join(winDir, "Minidump"), Category.CachesTemp);
        Add(Path.Join(winDir, "LiveKernelReports"), Category.CachesTemp);
        Add(Path.Join(winDir, "ccmcache"), Category.ManagedContent);
        Add(Path.Join(winDir, "ccmsetup"), Category.ManagedContent);
        Add(Path.Join(winDir, "CCM"), Category.ManagedContent);
        Add(Path.Join(winDir, "IMECache"), Category.ManagedContent);
        Add(Path.Join(winDir, "SoftwareDistribution"), Category.ManagedContent);
        Add(Path.Join(winDir, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization"),
            Category.ManagedContent);
        Add(paths.ProgramFiles, Category.Applications);
        Add(paths.ProgramFilesX86, Category.Applications);
        Add(Path.Join(programFilesX86, "Microsoft Intune Management Extension"), Category.ManagedContent);
        Add(Path.Join(programFilesX86, "Tanium"), Category.ManagedContent);
        Add(Path.Join(programFilesX86, "BigFix Enterprise"), Category.ManagedContent);
        Add(programData, Category.Applications);
        Add(Path.Join(programData, "PatchMyPC"), Category.ManagedContent);
        Add(Path.Join(programData, "Microsoft", "Windows", "WER"), Category.CachesTemp);
        Add(Path.Join(systemDrive, "Windows.old"), Category.UpgradeLeftovers);
        Add(Path.Join(systemDrive, "$WINDOWS.~BT"), Category.UpgradeLeftovers);
        Add(Path.Join(systemDrive, "$Windows.~WS"), Category.UpgradeLeftovers);
        Add(Path.Join(systemDrive, "ESD"), Category.UpgradeLeftovers);
        Add(Path.Join(systemDrive, "$GetCurrent"), Category.UpgradeLeftovers);
        Add(Path.Join(systemDrive, "$SysReset"), Category.UpgradeLeftovers);
        Add(Path.Join(systemDrive, "$Recycle.Bin"), Category.CachesTemp);
        Add(Path.Join(systemDrive, "System Volume Information"), Category.WindowsSystem);
        Add(Path.Join(systemDrive, "Recovery"), Category.WindowsSystem);
        Add(usersRoot, Category.UserDocuments);

        // 9.2.2 Profile-relative map, added once per profile folder.
        foreach (string profile in profileFolderPaths)
        {
            string profilePath = PathUtil.Normalize(profile);
            Add(Path.Join(profilePath, "AppData"), Category.AppData);
            Add(Path.Join(profilePath, "AppData", "Local", "Temp"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Local", "CrashDumps"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Local", "D3DSCache"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Local", "Microsoft", "Windows", "WER"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Local", "Microsoft", "Windows", "INetCache"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Local", "Microsoft", "Outlook"), Category.MailData);
            Add(Path.Join(profilePath, "AppData", "Local", "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Roaming", "Microsoft", "Teams"), Category.CachesTemp);
            Add(Path.Join(profilePath, "AppData", "Local", "npm-cache"), Category.Developer);
            Add(Path.Join(profilePath, "AppData", "Local", "pip", "Cache"), Category.Developer);
            Add(Path.Join(profilePath, "AppData", "Local", "Yarn", "Cache"), Category.Developer);
            Add(Path.Join(profilePath, ".nuget"), Category.Developer);
            Add(Path.Join(profilePath, ".gradle"), Category.Developer);
            Add(Path.Join(profilePath, ".m2"), Category.Developer);
        }

        // 9.2.3 OneDrive folders (the scanner adds the OneDrive* children of each profile to oneDriveRoots).
        foreach (string oneDrive in oneDriveRoots)
        {
            Add(oneDrive, Category.CloudSync);
        }

        return new ClassificationRules(systemDrive, usersRoot, map);
    }
}
