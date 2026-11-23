namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Writes the Disk Cleanup StateFlags7391 values (TECHNICAL_SPEC 15.6.6). Nothing else in the registry is written.</summary>
public interface IRegistryWriter
{
    IReadOnlyList<string> GetVolumeCacheHandlerNames();
    void SetStateFlag(string handlerName);    // HKLM\...\VolumeCaches\<handler> : StateFlags7391 = 2 (DWORD)
    void ClearStateFlag(string handlerName);  // delete StateFlags7391 if present
}
