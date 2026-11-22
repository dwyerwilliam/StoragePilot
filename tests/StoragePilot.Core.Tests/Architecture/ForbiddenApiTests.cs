using Xunit;

namespace StoragePilot.Core.Tests.Architecture;

/// <summary>Fails when a forbidden API appears outside its allowed files (§22.4, G-02, G-14).</summary>
public sealed class ForbiddenApiTests
{
    private sealed record Rule(string Token, string[] AllowedFiles, bool CoreOnly = false, string? AllowedSuffix = null);

    // Allowed paths are relative to src/ and use forward slashes. "nowhere" means no allowed files.
    private static readonly Rule[] Rules =
    [
        new("File.Delete(", ["StoragePilot.Core/Cleanup/FileDeleter.cs", "StoragePilot.Core/Logging/AppPaths.cs"]),
        new("Directory.Delete(", ["StoragePilot.Core/Cleanup/FileDeleter.cs"]),
        new("SHFileOperationW", ["StoragePilot.Core/Native/NativeMethods.cs", "StoragePilot.Core/Cleanup/RecycleBin.cs"]),
        new("SHEmptyRecycleBinW", ["StoragePilot.Core/Native/NativeMethods.cs", "StoragePilot.Core/Cleanup/RecycleBin.cs"]),
        new("Microsoft.VisualBasic", []),
        new(".Delete()", ["StoragePilot.Core/Cleanup/SystemAbstractions/ProfileRemover.cs"]),
        new("Process.Start", [
            "StoragePilot.Core/Cleanup/SystemAbstractions/SystemToolRunner.cs",
            "StoragePilot.Core/Worker/WorkerClient.cs",
            "StoragePilot.App/Services/ShellService.cs",
            "StoragePilot.App/Services/ElevationService.cs"]),
        new("dynamic ", ["StoragePilot.Core/Cleanup/SystemAbstractions/ConfigMgrCacheClient.cs"]),
        new("CreateSubKey(", ["StoragePilot.Core/Cleanup/SystemAbstractions/RegistryWriter.cs"]),
        new("DeleteValue(", ["StoragePilot.Core/Cleanup/SystemAbstractions/RegistryWriter.cs"]),
        new("DeleteSubKey", ["StoragePilot.Core/Cleanup/SystemAbstractions/RegistryWriter.cs"]),
        new("writable: true", ["StoragePilot.Core/Cleanup/SystemAbstractions/RegistryWriter.cs"]),
        new(".SetValue(", ["StoragePilot.Core/Cleanup/SystemAbstractions/RegistryWriter.cs"], CoreOnly: true),
        new("HttpClient", []),
        new("WebClient", []),
        new("WebRequest", []),
        new("System.Net.Sockets", []),
        new("RecurseSubdirectories = true", []),
        new("DateTime.Now", []),
        new("#pragma warning disable", []),
        new("async void", [], AllowedSuffix: ".xaml.cs"),
        new("Thread.Sleep(", []),
    ];

    [Fact]
    public void NoForbiddenApisOutsideAllowedFiles()
    {
        string root = FindRepositoryRoot();
        string srcFolder = Path.Join(root, "src");
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(srcFolder, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(srcFolder, file).Replace('\\', '/');
            string[] lines = File.ReadAllLines(file);

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith("///", StringComparison.Ordinal)
                    || trimmed.StartsWith("*", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var rule in Rules)
                {
                    if (rule.CoreOnly && !relative.StartsWith("StoragePilot.Core/", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!lines[i].Contains(rule.Token, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    bool allowed = rule.AllowedFiles.Contains(relative, StringComparer.Ordinal)
                        || (rule.AllowedSuffix is not null && relative.EndsWith(rule.AllowedSuffix, StringComparison.Ordinal));
                    if (!allowed)
                    {
                        violations.Add($"{relative}:{i + 1} uses forbidden token '{rule.Token}'");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, "Forbidden API use:\n" + string.Join("\n", violations));
    }

    private static string FindRepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (File.Exists(Path.Join(directory, "StoragePilot.sln")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException("StoragePilot.sln was not found above " + AppContext.BaseDirectory);
    }
}
