namespace StoragePilot.Core.Model;

/// <summary>State flags for a directory node.</summary>
[Flags]
public enum NodeFlags
{
    None = 0,
    AccessDenied = 1 << 0,            // could not open the directory
    Vanished = 1 << 1,                // deleted while scanning
    EnumerationError = 1 << 2,        // other error while listing
    ReparsePointNotFollowed = 1 << 3, // junction / symlink / mount point: shown, not traversed
    CloudFolder = 1 << 4,             // OneDrive (cloud files) placeholder folder: traversed
    Removed = 1 << 5,                 // removed by a cleanup or manual delete after the scan
}

/// <summary>State flags for a file record.</summary>
[Flags]
public enum FileFlags : byte
{
    None = 0,
    HardLinkDuplicate = 1 << 0,  // another link to this file was counted first (§8.8)
    CloudOnlineOnly = 1 << 1,    // OneDrive online-only (RECALL_ON_DATA_ACCESS or OFFLINE)
    CloudPinned = 1 << 2,        // "Always keep on this device"
    Removed = 1 << 3,            // removed after the scan
    ReparsePoint = 1 << 4,       // file is a reparse point (symlink file, app execution alias, …)
}
