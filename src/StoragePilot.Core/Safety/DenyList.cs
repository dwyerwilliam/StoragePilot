using System.IO.Enumeration;
using StoragePilot.Core.Platform;

namespace StoragePilot.Core.Safety;

/// <summary>Protected locations (TECHNICAL_SPEC 14.3). Lists A (absolute deny), B (protected prefixes), C (exceptions to B),
/// D (protected file names), E (protected root-level folders). All entries are normalized full paths.</summary>
public sealed class DenyList
{
    private static readonly string[] ProtectedFileNamePatterns =
        ["pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "ntuser.*", "UsrClass.dat*", "*.pst"];

    private static readonly string[] ProtectedRootFolderNames =
    [
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "Users", "Recovery", "Boot", "EFI",
        "System Volume Information", "$Recycle.Bin", "$WinREAgent", "$WINDOWS.~BT", "$Windows.~WS", "Windows.old",
        "ESD", "Config.Msi", "Documents and Settings", "PerfLogs", "$SysReset", "$GetCurrent",
    ];

    private readonly IReadOnlyList<string> _absoluteDeny;
    private readonly IReadOnlyList<string> _protectedPrefixes;
    private readonly IReadOnlyList<string> _exceptions;
    private readonly IReadOnlyList<string> _protectedRootFolders;
    private readonly IReadOnlyList<string> _oneDriveRoots;

    public DenyList(IKnownPaths paths, IReadOnlyList<string> profileFolders, IReadOnlyList<string> oneDriveRoots)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(profileFolders);
        ArgumentNullException.ThrowIfNull(oneDriveRoots);

        string systemDrive = PathUtil.Normalize(paths.SystemDrive);
        string winDir = PathUtil.Normalize(paths.WinDir);
        string programData = PathUtil.Normalize(paths.ProgramData);
        string programFiles = PathUtil.Normalize(paths.ProgramFiles);
        string programFilesX86 = PathUtil.Normalize(paths.ProgramFilesX86);
        string usersRoot = PathUtil.Normalize(paths.UsersRoot);
        List<string> profiles = profileFolders.Select(PathUtil.Normalize).ToList();

        // A. Absolute deny.
        var absolute = new List<string>
        {
            Join(winDir, "Installer"),
            Join(winDir, "WinSxS"),
            Join(winDir, "System32"),
            Join(winDir, "SysWOW64"),
            Join(winDir, "Boot"),
            Join(programData, "Package Cache"),
            Join(programData, "Microsoft", "Windows Defender"),
            Join(programData, "Microsoft", "Crypto"),
            Join(systemDrive, "System Volume Information"),
            Join(systemDrive, "Recovery"),
            Join(systemDrive, "Boot"),
            Join(systemDrive, "EFI"),
            Join(systemDrive, "$WinREAgent"),
            Join(systemDrive, "$Recycle.Bin"),
            Join(systemDrive, "Config.Msi"),
            Join(systemDrive, "Documents and Settings"),
            Join(usersRoot, "Default"),
            Join(usersRoot, "Default User"),
            Join(usersRoot, "All Users"),
            Join(usersRoot, "Public"),
        };

        // B. Protected prefixes.
        var prefixes = new List<string> { winDir, programFiles, programFilesX86, programData };

        // C. Exceptions inside B.
        var exceptions = new List<string>
        {
            Join(winDir, "Temp"),
            Join(winDir, "SoftwareDistribution", "Download"),
            Join(winDir, "Logs", "CBS"),
            Join(winDir, "Minidump"),
            Join(winDir, "LiveKernelReports"),
            Join(winDir, "MEMORY.DMP"),
            Join(winDir, "IMECache"),
            Join(programFilesX86, "Microsoft Intune Management Extension", "Content", "Incoming"),
            Join(programFilesX86, "Microsoft Intune Management Extension", "Content", "Staging"),
            Join(programFiles, "Microsoft Office", "Updates", "Download", "PackageFiles"),
            Join(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
            Join(programData, "Microsoft", "Windows", "WER", "ReportQueue"),
            Join(programData, "Microsoft", "Windows", "WER", "Temp"),
            Join(programData, "PatchMyPC", "Logs"),
        };

        foreach (string profile in profiles)
        {
            absolute.Add(Join(profile, "AppData", "Roaming", "Microsoft", "Protect"));
            absolute.Add(Join(profile, "AppData", "Roaming", "Microsoft", "Credentials"));
            absolute.Add(Join(profile, "AppData", "Local", "Microsoft", "Credentials"));
            absolute.Add(Join(profile, "AppData", "Roaming", "Microsoft", "SystemCertificates"));
            absolute.Add(Join(profile, "AppData", "Roaming", "Microsoft", "Crypto"));
            absolute.Add(Join(profile, "AppData", "Local", "Microsoft", "Vault"));
            absolute.Add(Join(profile, "AppData", "Local", "Microsoft", "Office"));
            absolute.Add(Join(profile, "AppData", "Local", "Microsoft", "OneDrive"));

            prefixes.Add(Join(profile, "AppData", "Roaming", "Microsoft", "Windows"));
            prefixes.Add(Join(profile, "AppData", "Local", "Microsoft", "Windows"));
            prefixes.Add(Join(profile, "AppData", "Local", "Packages"));

            exceptions.Add(Join(profile, "AppData", "Local", "Microsoft", "Windows", "WER", "ReportArchive"));
            exceptions.Add(Join(profile, "AppData", "Local", "Microsoft", "Windows", "WER", "ReportQueue"));
            exceptions.Add(Join(profile, "AppData", "Local", "Microsoft", "Windows", "WER", "Temp"));
            exceptions.Add(Join(profile, "AppData", "Local", "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache", "Microsoft", "MSTeams"));
        }

        _absoluteDeny = absolute;
        _protectedPrefixes = prefixes;
        _exceptions = exceptions;
        _protectedRootFolders = ProtectedRootFolderNames.Select(name => Join(systemDrive, name)).ToList();
        _oneDriveRoots = oneDriveRoots.Select(PathUtil.Normalize).ToList();
    }

    /// <summary>True when the normalized path is an absolute-deny entry or under one. OneDrive roots count only when
    /// includeOneDriveRoots is true (rule-based deletion). Manual recycle passes false (14.6).</summary>
    public bool IsAbsolutelyDenied(string normalizedPath, bool includeOneDriveRoots = true)
    {
        if (AnyCovers(_absoluteDeny, normalizedPath))
        {
            return true;
        }

        return includeOneDriveRoots && AnyCovers(_oneDriveRoots, normalizedPath);
    }

    /// <summary>True when the path is under a list B prefix and not covered by a list C exception.</summary>
    public bool IsProtectedWithoutException(string normalizedPath) =>
        AnyCovers(_protectedPrefixes, normalizedPath) && !AnyCovers(_exceptions, normalizedPath);

    /// <summary>List D: the file name matches a protected pattern (case-insensitive).</summary>
    public bool IsProtectedFileName(string fileName)
    {
        if (string.IsNullOrEmpty(fileName))
        {
            return false;
        }

        foreach (string pattern in ProtectedFileNamePatterns)
        {
            if (FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>List E: the path is, or is under, a protected direct child of the system drive.</summary>
    public bool IsProtectedRootFolder(string normalizedPath) => AnyCovers(_protectedRootFolders, normalizedPath);

    /// <summary>Validator and root check: a rule root may be used only when it is not absolutely denied and not protected
    /// without an exception (14.3).</summary>
    public bool IsRootAllowed(string normalizedRoot) =>
        !IsAbsolutelyDenied(normalizedRoot) && !IsProtectedWithoutException(normalizedRoot);

    /// <summary>Startup self-check (22.3): every list C exception that lies inside a list A entry. Must be empty.</summary>
    internal IReadOnlyList<string> ExceptionsInsideAbsoluteDeny() =>
        _exceptions.Where(exception => AnyCovers(_absoluteDeny, exception)).ToList();

    private static string Join(params string[] parts) => Path.Join(parts);

    private static bool AnyCovers(IReadOnlyList<string> roots, string path)
    {
        foreach (string root in roots)
        {
            if (PathUtil.IsSameOrUnder(path, root))
            {
                return true;
            }
        }

        return false;
    }
}
