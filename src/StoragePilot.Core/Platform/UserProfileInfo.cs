namespace StoragePilot.Core.Platform;

/// <summary>One user profile folder under UsersRoot (spec 10.1).</summary>
public sealed record UserProfileInfo(string Sid, string AccountName, string ProfilePath, bool IsInteractiveUser, bool IsProcessUser);
