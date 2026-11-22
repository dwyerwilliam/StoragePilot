using System.Text.Json;
using System.Text.Json.Serialization;

namespace StoragePilot.Core.Json;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Rules.RuleCatalogDocument))]          // Phase 6
internal sealed partial class StoragePilotJsonContext : JsonSerializerContext
{
}
