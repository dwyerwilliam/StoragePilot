using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Cleanup.SystemAbstractions;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Tests.Infrastructure;

/// <summary>Dictionary-backed policy source. Tests never read the real policy key (TECHNICAL_SPEC 19, 23 Phase 9).</summary>
public sealed class FakePolicySource : IPolicySource
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.OrdinalIgnoreCase);

    public FakePolicySource Set(string name, object? value)
    {
        _values[name] = value;
        return this;
    }

    public object? GetValue(string name) => _values.TryGetValue(name, out object? value) ? value : null;
}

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
                                                         string interactiveSid, string processSid) =>
        Candidates.Where(candidate => !protectedSids.Contains(candidate.Sid)).ToList();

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

/// <summary>Scripted services. Stop and Start only change this fake's state; no service is touched.</summary>
public sealed class FakeServiceControl : IServiceControl
{
    public Dictionary<string, ServiceState> States { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> StopCalls { get; } = new();
    public List<string> StartCalls { get; } = new();
    public bool StopSucceeds { get; set; } = true;
    public bool StartSucceeds { get; set; } = true;

    public ServiceState GetState(string serviceName) => States.GetValueOrDefault(serviceName, ServiceState.NotFound);

    public bool Stop(string serviceName, TimeSpan timeout)
    {
        StopCalls.Add(serviceName);
        if (StopSucceeds)
        {
            States[serviceName] = ServiceState.Stopped;
        }

        return StopSucceeds;
    }

    public bool Start(string serviceName, TimeSpan timeout)
    {
        StartCalls.Add(serviceName);
        if (StartSucceeds)
        {
            States[serviceName] = ServiceState.Running;
        }

        return StartSucceeds;
    }
}

/// <summary>Records tool runs and returns a scripted result. It never starts a process.</summary>
public sealed class FakeSystemToolRunner : ISystemToolRunner
{
    public List<string> Executables { get; } = new();
    public List<IReadOnlyList<string>> ArgumentLists { get; } = new();
    public int ExitCode { get; set; }
    public bool TimedOut { get; set; }
    public Exception? ThrowOnRun { get; set; }

    public Task<ToolResult> RunAsync(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        Executables.Add(executablePath);
        ArgumentLists.Add(arguments);
        if (ThrowOnRun is { } exception)
        {
            throw exception;
        }

        return Task.FromResult(new ToolResult(ExitCode, TimedOut, string.Empty, string.Empty));
    }
}

/// <summary>Scripted Disk Cleanup handler flags. Nothing is written to the registry.</summary>
public sealed class FakeRegistryWriter : IRegistryWriter
{
    public List<string> Handlers { get; } = new();
    public HashSet<string> Flagged { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> EverFlagged { get; } = new();

    public IReadOnlyList<string> GetVolumeCacheHandlerNames() => Handlers;

    public void SetStateFlag(string handlerName)
    {
        Flagged.Add(handlerName);
        EverFlagged.Add(handlerName);
    }

    public void ClearStateFlag(string handlerName) => Flagged.Remove(handlerName);
}
