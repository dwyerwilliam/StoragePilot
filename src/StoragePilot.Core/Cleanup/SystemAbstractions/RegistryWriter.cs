using Microsoft.Win32;

namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>The only code in the product that writes to the registry (TECHNICAL_SPEC 15.6.6, G-14). It touches only the
/// StateFlags7391 value under the 64-bit VolumeCaches key, and it never creates a key.</summary>
public sealed class RegistryWriter : IRegistryWriter
{
    private const string BaseKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
    private const string FlagName = "StateFlags7391";
    private const int FlagValue = 2;

    public IReadOnlyList<string> GetVolumeCacheHandlerNames()
    {
        using RegistryKey hive = OpenHive();
        using RegistryKey? root = hive.OpenSubKey(BaseKeyPath, writable: false);
        return root?.GetSubKeyNames() ?? Array.Empty<string>();
    }

    public void SetStateFlag(string handlerName)
    {
        using RegistryKey hive = OpenHive();
        using RegistryKey key = OpenHandler(hive, handlerName, writable: true)
            ?? throw new InvalidOperationException("The Disk Cleanup handler is not on this PC.");
        key.SetValue(FlagName, FlagValue, RegistryValueKind.DWord);
    }

    public void ClearStateFlag(string handlerName)
    {
        using RegistryKey hive = OpenHive();
        using RegistryKey? key = OpenHandler(hive, handlerName, writable: true);
        if (key is null)
        {
            return;
        }

        if (key.GetValue(FlagName) is not null)
        {
            key.DeleteValue(FlagName, throwOnMissingValue: false);
        }
    }

    private static RegistryKey OpenHive() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    private static RegistryKey? OpenHandler(RegistryKey hive, string handlerName, bool writable)
    {
        if (string.IsNullOrWhiteSpace(handlerName) || handlerName.Contains('\\') || handlerName.Contains('/'))
        {
            throw new ArgumentException("The handler name is not valid.", nameof(handlerName));
        }

        return hive.OpenSubKey(Path.Join(BaseKeyPath, handlerName), writable: writable);
    }
}
