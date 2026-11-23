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
[JsonSerializable(typeof(Cleanup.CleanupPlan))]                 // added in Phase 7
[JsonSerializable(typeof(Logging.AuditRecord))]                 // added in Phase 7
[JsonSerializable(typeof(Logging.SessionSummaryRecord))]        // added in Phase 7
[JsonSerializable(typeof(Worker.WorkerMessage))]                // added in Phase 8
[JsonSerializable(typeof(Reporting.ReportModel))]               // added in Phase 9
internal sealed partial class StoragePilotJsonContext : JsonSerializerContext
{
}
