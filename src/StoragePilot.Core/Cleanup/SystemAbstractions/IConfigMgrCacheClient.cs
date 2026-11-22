namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Access to the ConfigMgr client cache (§15.6.3). GetElements needs administrator rights.</summary>
public interface IConfigMgrCacheClient
{
    bool IsAvailable();                                   // ProgID resolves
    IReadOnlyList<ConfigMgrCacheElement> GetElements();   // admin required
    void DeleteElement(string cacheElementId);            // admin required
}

/// <summary>One element of the ConfigMgr client cache. SizeBytes is converted from KB by the client.</summary>
public sealed record ConfigMgrCacheElement(string CacheElementId, string ContentId, string Location,
                                           long SizeBytes, DateTime LastReferenceTimeUtc, int ReferenceCount);
