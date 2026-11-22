namespace StoragePilot.Core.Rules;

/// <summary>Read-only checks of the running system, used by preconditions (§12.6). Tests use a fake.</summary>
public interface ISystemProbe
{
    bool IsProcessRunning(string processName);     // name without ".exe"
    bool HklmKeyExists(string subKeyPath);          // 64-bit view, read-only
}
