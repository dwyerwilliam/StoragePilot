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
}
