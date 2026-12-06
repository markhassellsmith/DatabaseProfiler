using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Reports;

public class IndexModel : PageModel
{
    public sealed record ReportChoiceViewModel(string Title, string Description, string Format, string ActionText, string? PagePath, string? UnavailableReason = null);

    public IReadOnlyList<ReportChoiceViewModel> ReportChoices { get; private set; } = [];

    public string? DatabaseName { get; private set; }

    public string? ServerName { get; private set; }

    public void OnGet()
    {
        var connection = HttpContext.Session.GetConnection();

        ServerName = connection?.ServerName;
        DatabaseName = connection?.SelectedDatabaseName;

        var providerType = connection?.ProviderType ?? DatabaseProviderType.SqlServer;
        var providerName = DatabaseProviderCapabilities.GetDisplayName(providerType);
        var supportsReporting = DatabaseProviderCapabilities.Supports(providerType, DatabaseFeature.Reporting);
        var supportsScriptExport = DatabaseProviderCapabilities.Supports(providerType, DatabaseFeature.ScriptExport);
        var supportsRelationships = DatabaseProviderCapabilities.Supports(providerType, DatabaseFeature.Relationships);
        var supportsConstraints = DatabaseProviderCapabilities.Supports(providerType, DatabaseFeature.Constraints);
        var supportsErd = DatabaseProviderCapabilities.Supports(providerType, DatabaseFeature.Erd);

        ReportChoices =
        [
            new ReportChoiceViewModel(
                "Excel Report on the Selected Database",
                "Generate a Summary-only Excel report for the selected database as a whole.",
                "Excel",
                supportsReporting ? "Open database report" : "Not available yet",
                supportsReporting ? "/Reports/Database" : null,
                supportsReporting ? null : $"{providerName} database reporting is not available in this release yet."),
            new ReportChoiceViewModel(
                "Excel Report on Tables",
                "Combine table schema and profiling data into a detailed Excel report with one sheet per table.",
                "Excel",
                supportsReporting ? "Open table report" : "Not available yet",
                supportsReporting ? "/Reports/Tables" : null,
                supportsReporting ? null : $"{providerName} table reporting is not available in this release yet."),
            new ReportChoiceViewModel(
                "Excel Report on Relationships",
                "Generate a two-tab Excel report showing explicit foreign keys and suggested relationships based on naming patterns.",
                "Excel",
                supportsRelationships ? "Open relationships report" : "Not available yet",
                supportsRelationships ? "/Relationships/Index" : null,
                supportsRelationships ? null : $"{providerName} relationship reporting is not available in this release yet."),
            new ReportChoiceViewModel(
                "Excel Report on Constraints",
                "Generate an Excel report with separate sheets for each constraint type (Primary Keys, Foreign Keys, Unique, Check, Not Null).",
                "Excel",
                supportsConstraints ? "Open constraints report" : "Not available yet",
                supportsConstraints ? "/Constraints/Index" : null,
                supportsConstraints ? null : $"{providerName} constraint reporting is not available in this release yet."),
            new ReportChoiceViewModel(
                "Entity-Relationship Diagram",
                "Generate entity-relationship diagrams for Visio import or Mermaid markdown viewers. Export selected tables with relationships in SQL DDL or Mermaid format.",
                "SQL DDL | Mermaid",
                supportsErd ? "Open diagram export" : "Not available yet",
                supportsErd ? "/ERD/Index" : null,
                supportsErd ? null : $"{providerName} ERD generation is not available in this release yet."),
            new ReportChoiceViewModel(
                "Script Export (ZIP)",
                "Generate ZIP packages of SQL scripts for selected objects, including COMBINED.sql with GO separators.",
                "ZIP | SQL",
                supportsScriptExport ? "Open script export" : "Not available yet",
                supportsScriptExport ? "/Reports/ScriptExport" : null,
                supportsScriptExport ? null : $"{providerName} script export is not available in this release yet.")
        ];
    }
}
