using System.IO;
using System.Text.Json;
using Serilog;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.Services;

/// <summary>Reads and writes %LOCALAPPDATA%\StoragePilot\settings.json (§18.6).</summary>
public sealed class SettingsService
{
    private const long MinLargeFileBytes = 100L * 1024 * 1024;
    private const long MaxLargeFileBytes = 10L * 1024 * 1024 * 1024;

    private readonly ILogger _log;

    public SettingsService(ILogger log)
    {
        _log = log;
        Current = new UserSettings();
    }

    public UserSettings Current { get; private set; }

    /// <summary>Loads once at startup. A corrupt file is logged, renamed to settings.bad.json, and defaults are used.</summary>
    public UserSettings Load()
    {
        string path = AppPaths.SettingsFile;
        try
        {
            if (!File.Exists(path))
            {
                Current = new UserSettings();
                return Current;
            }

            UserSettings? loaded = JsonSerializer.Deserialize(File.ReadAllText(path), AppJsonContext.Default.UserSettings);
            Current = Normalize(loaded ?? new UserSettings());
        }
        catch (JsonException ex)
        {
            _log.Warning(ex, "settings.json is corrupt. It is renamed to settings.bad.json and defaults are used");
            MoveCorruptFileAside(path);
            Current = new UserSettings();
        }
        catch (IOException ex)
        {
            _log.Warning(ex, "settings.json could not be read. Defaults are used");
            Current = new UserSettings();
        }

        return Current;
    }

    /// <summary>Normalizes, then writes settings.json.tmp and moves it over settings.json.</summary>
    public void Save(UserSettings settings)
    {
        UserSettings normalized = Normalize(settings);
        Directory.CreateDirectory(AppPaths.UserRoot);

        string temporary = AppPaths.SettingsFile + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(normalized, AppJsonContext.Default.UserSettings));
        File.Move(temporary, AppPaths.SettingsFile, overwrite: true);

        Current = normalized;
    }

    private static UserSettings Normalize(UserSettings settings)
    {
        var exclusions = new List<string>();
        foreach (string entry in settings.Exclusions)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            string normalized;
            try
            {
                normalized = PathUtil.Normalize(entry.Trim());
            }
            catch (ArgumentException)
            {
                continue;   // not a usable path; skip it
            }
            catch (NotSupportedException)
            {
                continue;
            }

            if (!exclusions.Any(e => PathUtil.PathEquals(e, normalized)))
            {
                exclusions.Add(normalized);
            }
        }

        return settings with
        {
            Exclusions = exclusions,
            LargeFileThresholdBytes = Math.Clamp(settings.LargeFileThresholdBytes, MinLargeFileBytes, MaxLargeFileBytes),
        };
    }

    private void MoveCorruptFileAside(string path)
    {
        try
        {
            string bad = Path.Join(Path.GetDirectoryName(path), "settings.bad.json");
            File.Move(path, bad, overwrite: true);
        }
        catch (IOException ex)
        {
            _log.Warning(ex, "Could not rename the corrupt settings file");
        }
    }
}
