namespace StoragePilot.Core.Safety;

/// <summary>The guard's answer for one path. Reason is user-facing text when denied, "OK" when allowed.</summary>
public readonly record struct SafetyVerdict(bool Allowed, string Reason)
{
    public static SafetyVerdict Allow() => new(true, "OK");
    public static SafetyVerdict Deny(string reason) => new(false, reason);
}

/// <summary>What the caller intends to delete. Decides whether the allowed root itself may be the target (§14.4 step 10).</summary>
public enum DeleteIntent { FileUnderRoot, ExactFile, EmptyDirectoryUnderRoot, WholeFolderRoot }
