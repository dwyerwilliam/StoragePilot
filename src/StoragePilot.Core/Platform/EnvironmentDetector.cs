using System.Management;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;
using Serilog;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Platform;

/// <summary>
/// Detects the device, session and management tooling (spec 10.2). Read-only: it never writes to the registry,
/// and it never reads UserEmail. Every check is guarded on its own, so one failure never stops the others (FR-ENV-04).
/// </summary>
public sealed class EnvironmentDetector
{
    private const string WindowsNtKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string WindowsUpdateKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Wow64UninstallKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private readonly IKnownPaths _paths;
    private readonly ILogger _log;
    private readonly InteractiveUserResolver _userResolver;
    private readonly ProfileEnumerator _profileEnumerator;
    private readonly OneDriveLocator _oneDriveLocator;

    public EnvironmentDetector(IKnownPaths paths, ILogger log)
    {
        _paths = paths;
        _log = log;
        _userResolver = new InteractiveUserResolver(log);
        _profileEnumerator = new ProfileEnumerator(paths, log);
        _oneDriveLocator = new OneDriveLocator(log);
    }

    /// <summary>Runs the detection on a background thread.</summary>
    public Task<EnvironmentInfo> DetectAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Detect(cancellationToken), cancellationToken);

    private EnvironmentInfo Detect(CancellationToken cancellationToken)
    {
        // 1) OS and process user.
        int osBuild = Guard("OS build", () => Environment.OSVersion.Version.Build, 0);
        (int ubr, string displayVersion, string edition) = Guard("Windows version", ReadWindowsVersion, (0, string.Empty, string.Empty));
        string computerName = Guard("computer name", () => Environment.MachineName, string.Empty);
        bool elevated = Guard("elevation", IsElevated, false);
        (string processName, string processSid) = Guard("process user", ReadProcessIdentity, (string.Empty, string.Empty));
        cancellationToken.ThrowIfCancellationRequested();

        // 2) Interactive user, 3) profiles, 4) OneDrive accounts of the target profile.
        InteractiveUser? interactiveUser = Guard("interactive user", () => _userResolver.Resolve(), (InteractiveUser?)null);
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<UserProfileInfo> profiles = Guard("profiles",
            () => _profileEnumerator.GetProfiles(elevated, processSid, interactiveUser), (IReadOnlyList<UserProfileInfo>)Array.Empty<UserProfileInfo>());
        UserProfileInfo? target = profiles.FirstOrDefault(p => p.IsInteractiveUser) ?? profiles.FirstOrDefault(p => p.IsProcessUser);
        IReadOnlyList<OneDriveAccount> oneDrive = Guard("OneDrive accounts",
            () => _oneDriveLocator.GetAccounts(target), (IReadOnlyList<OneDriveAccount>)Array.Empty<OneDriveAccount>());
        cancellationToken.ThrowIfCancellationRequested();

        // 5) Management signals, 6) cleanmgr.
        ManagementSignals management = DetectManagement();
        bool cleanmgr = Guard("cleanmgr", () => File.Exists(Path.Join(Environment.SystemDirectory, "cleanmgr.exe")), false);

        var info = new EnvironmentInfo
        {
            OsBuild = osBuild,
            OsUbr = ubr,
            OsDisplayVersion = displayVersion,
            OsEdition = edition,
            ComputerName = computerName,
            IsElevated = elevated,
            ProcessUserName = processName,
            ProcessUserSid = processSid,
            InteractiveUser = interactiveUser,
            Management = management,
            Profiles = profiles,
            OneDriveAccounts = oneDrive,
            CleanmgrAvailable = cleanmgr,
        };

        _log.Information(
            "Environment: Windows build {Build}.{Ubr} {Version} {Edition}; elevated {Elevated}; process user {User}; " +
            "over the shoulder {OverTheShoulder}; managed {Managed}; domain joined {DomainJoined}; Entra joined {EntraJoined}; " +
            "Intune {Intune}; ConfigMgr {ConfigMgr}; Patch My PC {PatchMyPc}; profiles {Profiles}; OneDrive accounts {OneDrive}; " +
            "cleanmgr {Cleanmgr}",
            osBuild, ubr, displayVersion, edition, elevated, processName, info.IsOverTheShoulder, management.IsManaged,
            management.DomainJoined, management.EntraJoined, management.IntuneEnrolled, management.ConfigMgrClient,
            management.PatchMyPc, profiles.Count, oneDrive.Count, cleanmgr);

        return info;
    }

    /// <summary>Runs one check. A failure is logged as a Warning and the "not detected" value is returned (FR-ENV-04).</summary>
    private T Guard<T>(string check, Func<T> probe, T notDetected)
    {
        try
        {
            return probe();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Warning(ex, "Environment check failed: {Check}", check);
            return notDetected;
        }
    }

    private static (int Ubr, string DisplayVersion, string Edition) ReadWindowsVersion()
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = hklm.OpenSubKey(WindowsNtKey, writable: false);
        int ubr = key?.GetValue("UBR") is int value ? value : 0;
        string displayVersion = key?.GetValue("DisplayVersion") as string ?? string.Empty;
        string edition = key?.GetValue("EditionID") as string ?? string.Empty;
        return (ubr, displayVersion, edition);
    }

    private static bool IsElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static (string Name, string Sid) ReadProcessIdentity()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return (identity.Name, identity.User?.Value ?? string.Empty);
    }

    private ManagementSignals DetectManagement()
    {
        (bool domainJoined, string? domainName) = Guard("domain membership", ReadDomain, (false, (string?)null));
        (bool entraJoined, string? tenantName) = Guard("Entra join", ReadEntraJoin, (false, (string?)null));
        bool intune = Guard("Intune enrollment", ReadIntuneEnrollment, false);
        bool ime = Guard("Intune Management Extension", () => ServiceExists("IntuneManagementExtension"), false);
        bool configMgr = Guard("ConfigMgr client", () => ServiceExists("CcmExec"), false);
        string? ccmCache = configMgr
            ? Guard("ConfigMgr cache path", ReadConfigMgrCachePath, Path.Join(_paths.WinDir, "ccmcache"))
            : null;
        IReadOnlyList<string> pmpcEvidence = Guard("Patch My PC", DetectPatchMyPc, (IReadOnlyList<string>)Array.Empty<string>());

        return new ManagementSignals
        {
            DomainJoined = domainJoined,
            DomainName = domainName,
            EntraJoined = entraJoined,
            EntraTenantName = tenantName,
            IntuneEnrolled = intune,
            IntuneManagementExtension = ime,
            ConfigMgrClient = configMgr,
            ConfigMgrCachePath = ccmCache,
            PatchMyPc = pmpcEvidence.Count > 0,
            PatchMyPcEvidence = pmpcEvidence,
            WsusConfigured = Guard("WSUS", ReadWsusConfigured, false),
            FsLogixProfiles = Guard("FSLogix", () => ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\FSLogix\Profiles", "Enabled") == 1, false),
            CitrixVda = Guard("Citrix VDA", () => ServiceExists("BrokerAgent"), false),
            AzureVirtualDesktop = Guard("Azure Virtual Desktop", () => ServiceExists("RDAgentBootLoader"), false),
            Tanium = Guard("Tanium", () => ServiceExists("Tanium Client"), false),
            BigFix = Guard("BigFix", () => ServiceExists("BESClient"), false),
        };
    }

    /// <summary>Domain name from Win32_ComputerSystem. The domain is only reported when PartOfDomain is true.</summary>
    private static (bool Joined, string? Domain) ReadDomain()
    {
        var options = new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(10) };
        using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\cimv2"),
            new ObjectQuery("SELECT PartOfDomain, Domain FROM Win32_ComputerSystem"), options);
        using ManagementObjectCollection results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            bool partOfDomain = item["PartOfDomain"] is true;
            return (partOfDomain, partOfDomain ? item["Domain"] as string : null);
        }

        return (false, null);
    }

    /// <summary>Entra joined when JoinInfo has a subkey. The tenant name is the DisplayName of the first TenantInfo subkey.</summary>
    private static (bool Joined, string? Tenant) ReadEntraJoin()
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? joinInfo = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo", writable: false);
        if (joinInfo is null || joinInfo.SubKeyCount == 0)
        {
            return (false, null);
        }

        using RegistryKey? tenants = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\TenantInfo", writable: false);
        string? firstTenant = tenants?.GetSubKeyNames().FirstOrDefault();
        if (tenants is null || firstTenant is null)
        {
            return (true, null);
        }

        using RegistryKey? tenant = tenants.OpenSubKey(firstTenant, writable: false);
        return (true, tenant?.GetValue("DisplayName") as string);
    }

    private static bool ReadIntuneEnrollment()
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? enrollments = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments", writable: false);
        if (enrollments is null)
        {
            return false;
        }

        foreach (string name in enrollments.GetSubKeyNames())
        {
            using RegistryKey? enrollment = enrollments.OpenSubKey(name, writable: false);
            if (string.Equals(enrollment?.GetValue("ProviderID") as string, "MS DM Server", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>CacheConfig.Location from the ConfigMgr agent. Returns null when WMI gives no value (the caller falls back).</summary>
    private static string? ReadConfigMgrCachePath()
    {
        var options = new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(10) };
        using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\ccm\SoftMgmtAgent"),
            new ObjectQuery("SELECT Location FROM CacheConfig"), options);
        using ManagementObjectCollection results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            if (item["Location"] is string location && !string.IsNullOrWhiteSpace(location))
            {
                return location;
            }
        }

        return null;
    }

    /// <summary>Any one piece of evidence is enough. Returns short descriptions, never file contents.</summary>
    private IReadOnlyList<string> DetectPatchMyPc()
    {
        var evidence = new List<string>();

        if (Guard("Patch My PC folder", () => Directory.Exists(Path.Join(_paths.ProgramData, "PatchMyPC")), false))
        {
            evidence.Add("ProgramData folder PatchMyPC");
        }

        bool logFound = Guard("Patch My PC logs", () =>
        {
            string logFolder = Path.Join(_paths.WinDir, "CCM", "Logs");
            return Directory.Exists(logFolder) && Directory.EnumerateFiles(logFolder, "PatchMyPC*.log").Any();
        }, false);
        if (logFound)
        {
            evidence.Add("ConfigMgr log PatchMyPC*.log");
        }

        foreach (string uninstallKey in new[] { UninstallKey, Wow64UninstallKey })
        {
            if (Guard("Patch My PC uninstall entries", () => HasUninstallEntry(uninstallKey, "Patch My PC"), false))
            {
                evidence.Add("uninstall entry " + uninstallKey);
            }
        }

        return evidence;
    }

    private static bool HasUninstallEntry(string keyPath, string displayNamePrefix)
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? uninstall = hklm.OpenSubKey(keyPath, writable: false);
        if (uninstall is null)
        {
            return false;
        }

        foreach (string name in uninstall.GetSubKeyNames())
        {
            using RegistryKey? entry = uninstall.OpenSubKey(name, writable: false);
            string? displayName = entry?.GetValue("DisplayName") as string;
            if (displayName is not null && displayName.StartsWith(displayNamePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>WSUS is configured when WUServer is set and AU\UseWUServer is 1.</summary>
    private static bool ReadWsusConfigured()
    {
        using RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? policy = hklm.OpenSubKey(WindowsUpdateKey, writable: false);
        string? server = policy?.GetValue("WUServer") as string;
        return !string.IsNullOrWhiteSpace(server) && ReadDword(RegistryHive.LocalMachine, WindowsUpdateKey + @"\AU", "UseWUServer") == 1;
    }

    private static int? ReadDword(RegistryHive hive, string keyPath, string valueName)
    {
        using RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = root.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(valueName) is int value ? value : null;
    }

    /// <summary>True when a service with this name exists. The service list is read-only and disposed.</summary>
    private static bool ServiceExists(string serviceName)
    {
        ServiceController[] services = ServiceController.GetServices();
        try
        {
            return services.Any(s => string.Equals(s.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            foreach (ServiceController service in services)
            {
                service.Dispose();
            }
        }
    }
}
