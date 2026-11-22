namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Finds and removes unused user profiles (§15.6.9). Remove is not available before Phase 8.</summary>
public interface IProfileRemover
{
    IReadOnlyList<RemovableProfile> GetCandidates(int minDaysUnused, IReadOnlySet<string> protectedSids,
                                                  string interactiveSid, string processSid);
    void Remove(string sid);
}

/// <summary>A profile that is old enough to be offered for removal. LastUseUtc is the later of LastUseTime and NTUSER.DAT.</summary>
public sealed record RemovableProfile(string Sid, string AccountName, string LocalPath, DateTime LastUseUtc);
