using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static StoragePilot.Core.Native.Win32Constants;

namespace StoragePilot.Core.Native;

/// <summary>Enables SeBackupPrivilege for the current process when elevated (FR-SCN-11).</summary>
internal static class PrivilegeHelper
{
    /// <returns>true if the privilege is now enabled.</returns>
    public static bool TryEnableBackupPrivilege(Serilog.ILogger log)
    {
        using Process process = Process.GetCurrentProcess();

        bool opened = NativeMethods.OpenProcessToken(
            process.Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out SafeAccessTokenHandle token);
        using (token)
        {
            if (!opened)
            {
                log.Warning("Could not open the process token, Win32 error {Error}.", Marshal.GetLastPInvokeError());
                return false;
            }

            if (!NativeMethods.LookupPrivilegeValueW(null, "SeBackupPrivilege", out NativeMethods.LUID luid))
            {
                log.Warning("Could not look up SeBackupPrivilege, Win32 error {Error}.", Marshal.GetLastPInvokeError());
                return false;
            }

            var newState = new NativeMethods.TOKEN_PRIVILEGES_SINGLE
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SE_PRIVILEGE_ENABLED,
            };

            // AdjustTokenPrivileges returns true even when the privilege was not assigned,
            // so the last error must be checked as well.
            bool adjusted = NativeMethods.AdjustTokenPrivileges(token, false, ref newState, 0, IntPtr.Zero, IntPtr.Zero);
            int lastError = Marshal.GetLastPInvokeError();
            bool enabled = adjusted && lastError != ERROR_NOT_ALL_ASSIGNED;

            log.Information("SeBackupPrivilege enabled: {Enabled} (adjusted: {Adjusted}, Win32 error {Error}).",
                enabled, adjusted, lastError);
            return enabled;
        }
    }
}
