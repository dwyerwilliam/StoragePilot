using System.Text.Json;
using StoragePilot.Core.Json;

namespace StoragePilot.Core.Reporting;

/// <summary>Writes the report as JSON with the source-generated serializer (TECHNICAL_SPEC 21.2).</summary>
public static class JsonReportWriter
{
    public static string ToJson(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return JsonSerializer.Serialize(model, StoragePilotJsonContext.Default.ReportModel);
    }
}
