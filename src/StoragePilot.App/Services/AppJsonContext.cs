using System.Text.Json.Serialization;

namespace StoragePilot.App.Services;

/// <summary>Source-generated JSON for settings.json (no reflection, §12.2 style).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UserSettings))]
public partial class AppJsonContext : JsonSerializerContext
{
}
