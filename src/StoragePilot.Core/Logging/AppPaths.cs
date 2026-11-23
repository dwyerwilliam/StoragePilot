using StoragePilot.Core.Safety;

namespace StoragePilot.Core.Logging;

/// <summary>Well-known Storage Pilot folders. Rule targets never use these (§10.5).</summary>
public static class AppPaths
{
    public static string UserRoot { get; } =
        Path.Join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "StoragePilot");
    public static string UserLogs { get; } = Path.Join(UserRoot, "Logs");
    public static string UserAudit { get; } = Path.Join(UserRoot, "Audit");
    public static string Work { get; } = Path.Join(UserRoot, "Work");
    public static string SettingsFile { get; } = Path.Join(UserRoot, "settings.json");
    public static string MachineRoot { get; } =
        Path.Join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData), "StoragePilot");
    public static string MachineLogs { get; } = Path.Join(MachineRoot, "Logs");
    public static string MachineAudit { get; } = Path.Join(MachineRoot, "Audit");
    public static string DefaultReports { get; } = Path.Join(MachineRoot, "Reports");

    /// <summary>Creates the user folders. Machine folders are created only by elevated code (§20.1).</summary>
    public static void EnsureUserFolders()
    {
        Directory.CreateDirectory(UserRoot);
        Directory.CreateDirectory(UserLogs);
        Directory.CreateDirectory(UserAudit);
        Directory.CreateDirectory(Work);
    }

    /// <summary>Deletes one of Storage Pilot's own files. Only a file strictly under Work or UserLogs is allowed, and a reparse point
    /// is never deleted (15.6 and 20.1). This is the single File.Delete outside FileDeleter (G-02). Anything else throws
    /// InvalidOperationException before any file is touched.</summary>
    public static void DeleteOwnFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = PathUtil.Normalize(path);
        if (!PathUtil.IsStrictlyUnder(full, Work) && !PathUtil.IsStrictlyUnder(full, UserLogs))
        {
            throw new InvalidOperationException("Storage Pilot only deletes its own work and log files.");
        }

        if (!File.Exists(full))
        {
            return;
        }

        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Storage Pilot doesn't delete links.");
        }

        File.Delete(full);
    }

    /// <summary>Removes Work files older than one day (16.2). Runs at startup. A file that cannot be removed is logged and skipped.</summary>
    public static void CleanOldWorkFiles()
    {
        if (!Directory.Exists(Work))
        {
            return;
        }

        DateTime cutoffUtc = DateTime.UtcNow.AddDays(-1);
        foreach (string file in Directory.EnumerateFiles(Work))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                {
                    DeleteOwnFile(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Serilog.Log.Warning(ex, "An old work file could not be removed: {Path}", file);
            }
        }
    }
}
