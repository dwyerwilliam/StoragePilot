using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Tests.Infrastructure;

/// <summary>Shared setup for file-system tests. Everything they touch lives inside a TestSandbox (G-06).</summary>
public static class FsTestHelpers
{
    public static Serilog.ILogger Log => Serilog.Core.Logger.None;

    /// <summary>The guard needs the sandbox on the system drive (14.4 step 7). Tests return early when it is not.</summary>
    public static bool IsOnSystemDrive(TestSandbox sandbox) =>
        PathUtil.IsStrictlyUnder(PathUtil.Normalize(sandbox.Root), PathUtil.SystemDriveRoot);

    /// <summary>A guard whose protected locations are inside the sandbox, with the given profile folders.</summary>
    public static PathSafetyGuard CreateGuard(TestSandbox sandbox, PolicySettings? policy = null,
                                              IReadOnlyList<string>? exclusions = null, IReadOnlyList<string>? profiles = null)
    {
        var denyList = new DenyList(new SandboxKnownPaths(sandbox), profiles ?? [], []);
        return new PathSafetyGuard(denyList, policy ?? new PolicySettings(), exclusions ?? [], Log);
    }

    public static FileDeleter CreateDeleter(PathSafetyGuard guard, bool dryRun = false) =>
        new(guard, dryRun, Log);

    /// <summary>A profile whose folders are inside the sandbox: Users\dana.</summary>
    public static UserProfileInfo SandboxProfile(TestSandbox sandbox) =>
        new("S-1-5-21-1-1-1-1000", "dana", sandbox.PathOf("Users\\dana"), IsInteractiveUser: true, IsProcessUser: true);

    /// <summary>An environment that is not elevated and not over the shoulder, with one profile.</summary>
    public static EnvironmentInfo MakeEnvironment(UserProfileInfo profile, bool elevated = false) =>
        new()
        {
            OsBuild = 26100,
            OsUbr = 0,
            OsDisplayVersion = "24H2",
            OsEdition = "Pro",
            ComputerName = "TESTPC",
            IsElevated = elevated,
            ProcessUserName = "TESTPC\\dana",
            ProcessUserSid = profile.Sid,
            InteractiveUser = new InteractiveUser("", profile.AccountName, profile.Sid, profile.ProfilePath),
            Management = new ManagementSignals(),
            Profiles = [profile],
            OneDriveAccounts = [],
            CleanmgrAvailable = true,
        };

    /// <summary>A full execution context. Recycle Bin is always dry run (15.3).</summary>
    public static CleanupExecutionContext CreateContext(TestSandbox sandbox, UserProfileInfo profile, bool dryRun = false, bool elevated = false,
                                                        PolicySettings? policy = null)
    {
        var paths = new SandboxKnownPaths(sandbox);
        PathSafetyGuard guard = CreateGuard(sandbox, profiles: [profile.ProfilePath]);
        return new CleanupExecutionContext
        {
            Environment = MakeEnvironment(profile, elevated),
            Paths = paths,
            Policy = policy ?? new PolicySettings(),
            Tokens = new PathTokenResolver(paths, []),
            Targets = new TargetExpander(Log),
            Guard = guard,
            Deleter = CreateDeleter(guard, dryRun),
            RecycleBin = new RecycleBin(dryRun: true, Log),
            UserExclusions = [],
            NowUtc = DateTime.UtcNow,
            OwnerWindow = IntPtr.Zero,
            DryRun = dryRun,
        };
    }

    /// <summary>A user rule. Targets are given as-is, for example "{Temp}".</summary>
    public static RuleDefinition UserRule(string id, ActionType type, params TargetDefinition[] targets) =>
        new()
        {
            Id = id,
            Title = "Test rule",
            Summary = "Test rule.",
            Description = "Test rule.",
            WhySafe = "Test rule.",
            Consequence = "Test rule.",
            Safety = SafetyLevel.Safe,
            Scope = RuleScope.User,
            Category = Category.CachesTemp,
            Targets = targets,
            Action = new ActionDefinition
            {
                Type = type,
                ItemSelection = type is ActionType.DeleteItems or ActionType.RecycleItems ? ItemSelection.PerItem : ItemSelection.Bulk,
            },
        };

    /// <summary>A machine rule with the given action parameters. Targets are given as-is, for example "{WinDir}\ccmcache".</summary>
    public static RuleDefinition MachineRule(string id, ActionType type, Dictionary<string, string>? parameters = null, params TargetDefinition[] targets) =>
        new()
        {
            Id = id,
            Title = "Test machine rule",
            Summary = "Test rule.",
            Description = "Test rule.",
            WhySafe = "Test rule.",
            Consequence = "Test rule.",
            Safety = SafetyLevel.Safe,
            Scope = RuleScope.Machine,
            Category = Category.CachesTemp,
            Targets = targets,
            Action = new ActionDefinition
            {
                Type = type,
                Parameters = parameters ?? new Dictionary<string, string>(),
            },
        };

    public static CleanupAction UserAction(RuleDefinition rule, UserProfileInfo profile, IReadOnlyList<ApprovedItem>? items = null) =>
        new()
        {
            RuleId = rule.Id,
            ActionType = rule.Action.Type,
            Scope = RuleScope.User,
            DeleteMode = DeleteMode.Permanent,
            ProfileSids = [profile.Sid],
            ApprovedItems = items,
        };

    /// <summary>Every file and folder under the sandbox, without following reparse points.</summary>
    public static HashSet<string> Snapshot(TestSandbox sandbox)
    {
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(sandbox.Root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string child in Directory.EnumerateFileSystemEntries(directory))
            {
                entries.Add(child);
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0 && Directory.Exists(child))
                {
                    pending.Push(child);
                }
            }
        }

        return entries;
    }

    /// <summary>Asserts that every path that disappeared since the snapshot was inside the sandbox (G-06).</summary>
    public static void AssertRemovedOnlyInside(TestSandbox sandbox, HashSet<string> before)
    {
        HashSet<string> after = Snapshot(sandbox);
        foreach (string path in before)
        {
            if (!after.Contains(path))
            {
                sandbox.AssertInside(path);
            }
        }
    }
}
