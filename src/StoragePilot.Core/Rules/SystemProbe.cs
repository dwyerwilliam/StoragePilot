using System.Diagnostics;
using Microsoft.Win32;

namespace StoragePilot.Core.Rules;

/// <summary>Reads process and registry state. Registry access is read-only (§12.6).</summary>
public sealed class SystemProbe : ISystemProbe
{
    public bool IsProcessRunning(string processName)
    {
        Process[] processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }

    public bool HklmKeyExists(string subKeyPath)
    {
        using RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = machine.OpenSubKey(subKeyPath);
        return key is not null;
    }
}
