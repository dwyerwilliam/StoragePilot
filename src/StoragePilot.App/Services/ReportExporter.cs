using System.IO;
using System.Text;
using Serilog;
using StoragePilot.Core.Reporting;

namespace StoragePilot.App.Services;

/// <summary>Saves a report chosen by the user (SCR-10, §18.6). Used by the Plan and Results pages.</summary>
public sealed class ReportExporter
{
    private readonly DialogService _dialogs;
    private readonly ILogger _log;

    public ReportExporter(DialogService dialogs, ILogger log)
    {
        _dialogs = dialogs;
        _log = log;
    }

    /// <summary>The body of the Phase 9 ResultsViewModel.ExportReport, moved here unchanged: AskSavePath("report-{ComputerName}-{yyyyMMdd-HHmmss}.html",
    /// "Web page (*.html)|*.html|JSON (*.json)|*.json"); ".json" → JsonReportWriter, anything else → HtmlReportWriter; UTF-8 without BOM;
    /// IOException or UnauthorizedAccessException → log Error and ShowError("The report could not be saved. Choose another location.").</summary>
    public void Export(ReportModel report)
    {
        string? path = _dialogs.AskSavePath(
            $"report-{report.ComputerName}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.html",
            "Web page (*.html)|*.html|JSON (*.json)|*.json");
        if (path is null)
        {
            return;
        }

        string text = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? JsonReportWriter.ToJson(report)
            : HtmlReportWriter.ToHtml(report);
        try
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
            _log.Information("The report was exported to {Path}", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(ex, "The report could not be written to {Path}", path);
            _dialogs.ShowError("The report could not be saved. Choose another location.");
        }
    }
}
