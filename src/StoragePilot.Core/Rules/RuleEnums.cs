namespace StoragePilot.Core.Rules;

public enum SafetyLevel { Safe, Review, Advanced, InfoOnly }

public enum RuleScope { User, Machine }

public enum ProfileMode { TargetUser, AllProfilesWhenElevated }

public enum TargetMode { Directory, File, WholeFolder }

public enum ActionType
{
    DeleteMatchingFiles, DeleteItems, RecycleItems, EmptyRecycleBin, WindowsUpdateCache,
    DeliveryOptimizationCache, ConfigMgrCache, DiskCleanupHandlers, DismComponentCleanup,
    OneDriveFreeUpSpace, RemoveUserProfiles, InfoOnly,
}

public enum DeleteMode { Permanent, RecycleBin }

public enum ItemSelection { Bulk, PerItem }

public enum EstimateSource { Scan, Api, Special, None }

public enum FindingStatus { Available, NeedsAdmin, Blocked, DisabledByPolicy, NotApplicable, NothingFound }

public enum SizeConfidence { Exact, Approximate, Unknown }

public enum FindingItemKind { File, FolderContents, WholeFolder, CacheElement, Profile, Aggregate }
