namespace StoragePilot.Core.Platform;

/// <summary>One OneDrive account of the interactive user. Account identifiers are never read or logged.</summary>
public sealed record OneDriveAccount(string AccountKey, string DisplayName, string UserFolder, bool IsBusiness);
