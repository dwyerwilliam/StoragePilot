namespace StoragePilot.Core.Platform;

/// <summary>Everything we know about this device and session.</summary>
public sealed record EnvironmentInfo
{
    public required int OsBuild { get; init; }
    public required int OsUbr { get; init; }
    public required string OsDisplayVersion { get; init; }   // e.g. "24H2"
    public required string OsEdition { get; init; }          // e.g. "Enterprise"
    public required string ComputerName { get; init; }
    public required bool IsElevated { get; init; }
    public required string ProcessUserName { get; init; }    // "CONTOSO\adm-sam"
    public required string ProcessUserSid { get; init; }
    public required InteractiveUser? InteractiveUser { get; init; }
    public required ManagementSignals Management { get; init; }
    public required IReadOnlyList<UserProfileInfo> Profiles { get; init; }
    public required IReadOnlyList<OneDriveAccount> OneDriveAccounts { get; init; } // interactive user only
    public required bool CleanmgrAvailable { get; init; }

    /// <summary>True when an admin elevated with a different account than the signed-in user (FR-ENV-02).</summary>
    public bool IsOverTheShoulder =>
        InteractiveUser is not null &&
        !string.Equals(InteractiveUser.Sid, ProcessUserSid, StringComparison.OrdinalIgnoreCase);

    /// <summary>The profile that "your files" rules target: the interactive user, never the elevated admin.</summary>
    public UserProfileInfo? TargetUserProfile => Profiles.FirstOrDefault(p => p.IsInteractiveUser)
                                                  ?? Profiles.FirstOrDefault(p => p.IsProcessUser);
}

public sealed record InteractiveUser(string Domain, string UserName, string Sid, string ProfilePath)
{
    public string DisplayName => string.IsNullOrEmpty(Domain) ? UserName : $"{Domain}\\{UserName}";
}
