using Microsoft.Win32;

namespace StoragePilot.Core.Policy;

/// <summary>Reads the policy values from HKLM\SOFTWARE\Policies\StoragePilot (TECHNICAL_SPEC 19.1, 19.2). Read only.</summary>
public sealed class RegistryPolicySource : IPolicySource
{
    public const string KeyPath = @"SOFTWARE\Policies\StoragePilot";

    /// <summary>HKLM, 64-bit view, opened read-only (writable: false). A missing key or value returns null.
    /// DWORD → int, MULTI_SZ → string[], SZ/EXPAND_SZ → string (the raw value).</summary>
    public object? GetValue(string name)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(KeyPath, writable: false);
        return key?.GetValue(name);
    }
}
