using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Rules;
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

            UserSettings? loaded = JsonSerializer.Deserialize(ApplyJsonDefaults(File.ReadAllText(path)), AppJsonContext.Default.UserSettings);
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

    /// <summary>
    /// Source-generated deserialization sets an omitted member to its CLR default, not to the record initializer
    /// (§12.3). That would make PersonalFilesMode Permanent for a settings file written before Phase 6, and leave
    /// lists null. Missing members are therefore filled with the §18.6 defaults in the JSON tree first.
    /// </summary>
    private static string ApplyJsonDefaults(string json)
    {
        JsonNode? root = JsonNode.Parse(json, null, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        if (root is not JsonObject obj)
        {
            return json;
        }

        if (!obj.ContainsKey("personalFilesMode"))
        {
            obj["personalFilesMode"] = JsonValue.Create((int)DeleteMode.RecycleBin);
        }

        if (!obj.ContainsKey("minAgeOverrides"))
        {
            obj["minAgeOverrides"] = new JsonObject();
        }

        if (!obj.ContainsKey("exclusions"))
        {
            obj["exclusions"] = new JsonArray();
        }

        if (!obj.ContainsKey("largeFileThresholdBytes"))
        {
            obj["largeFileThresholdBytes"] = JsonValue.Create(1L << 30);
        }

        return obj.ToJsonString();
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
