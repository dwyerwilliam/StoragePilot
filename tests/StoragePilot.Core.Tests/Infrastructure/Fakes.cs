using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Tests.Infrastructure;

/// <summary>
/// Pure string implementation of IKnownPaths for resolver tests. It never touches the disk: every location is a
/// string under the real system drive, so nothing outside a test's own assertions can be read or changed.
/// </summary>
public sealed class FakeKnownPaths : IKnownPaths
{
    public string SystemDrive => PathUtil.SystemDriveRoot;
    public string WinDir => Path.Join(SystemDrive, "Windows");
    public string ProgramData => Path.Join(SystemDrive, "ProgramData");
    public string ProgramFiles => Path.Join(SystemDrive, "Program Files");
    public string ProgramFilesX86 => Path.Join(SystemDrive, "Program Files (x86)");
    public string UsersRoot => Path.Join(SystemDrive, "Users");

    public UserFolders GetUserFolders(UserProfileInfo profile)
    {
        string userProfile = profile.ProfilePath;
        string localAppData = Path.Join(userProfile, "AppData", "Local");
        return new UserFolders(
            userProfile,
            localAppData,
            Path.Join(userProfile, "AppData", "Roaming"),
            Path.Join(userProfile, "Downloads"),
            Path.Join(localAppData, "Temp"));
    }
}

/// <summary>Scripted process and registry state. Nothing is read from the real machine.</summary>
public sealed class FakeSystemProbe : ISystemProbe
{
    public HashSet<string> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ExistingKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsProcessRunning(string processName) => RunningProcesses.Contains(processName);

    public bool HklmKeyExists(string subKeyPath) => ExistingKeys.Contains(subKeyPath);
}

/// <summary>Scripted ConfigMgr cache. DeleteElement only records the id; it never calls a real client.</summary>
public sealed class FakeConfigMgrCacheClient : IConfigMgrCacheClient
{
    public bool Available { get; set; } = true;
    public List<ConfigMgrCacheElement> Elements { get; } = new();
    public List<string> DeletedIds { get; } = new();

    public bool IsAvailable() => Available;

    public IReadOnlyList<ConfigMgrCacheElement> GetElements() => Elements;

    public void DeleteElement(string cacheElementId) => DeletedIds.Add(cacheElementId);
}

/// <summary>Scripted profile candidates. Remove only records the SID; it never deletes a profile.</summary>
public sealed class FakeProfileRemover : IProfileRemover
{
    public List<RemovableProfile> Candidates { get; } = new();
    public List<string> RemovedSids { get; } = new();

    public IReadOnlyList<RemovableProfile> GetCandidates(int minDaysUnused, IReadOnlySet<string> protectedSids,
                                                         string interactiveSid, string processSid) => Candidates;

    public void Remove(string sid) => RemovedSids.Add(sid);
}

/// <summary>Records calls to the machine host and returns NotRun for every action. It never runs anything.</summary>
public sealed class FakeMachineActionHost : IMachineActionHost
{
    private readonly Action? _onRun;

    public FakeMachineActionHost(Action? onRun = null)
    {
        _onRun = onRun;
    }

    public int CallCount { get; private set; }

    public Task<IReadOnlyList<ActionResult>> RunAsync(IReadOnlyList<CleanupAction> actions, CleanupPlan plan,
                                                      IProgress<ActionProgress> progress, CancellationToken stopToken)
    {
        CallCount++;
        _onRun?.Invoke();
        IReadOnlyList<ActionResult> results = actions
            .Select(action => new ActionResult { RuleId = action.RuleId, Outcome = ActionOutcome.NotRun, Message = "Test host." })
            .ToList();
        return Task.FromResult(results);
    }
}
