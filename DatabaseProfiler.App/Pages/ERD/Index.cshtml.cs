using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Reporting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using System.Text;

namespace DatabaseProfiler.App.Pages.ERD;

public class IndexModel : PageModel
{
    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly ErdGenerationService _erdGenerationService;
    private readonly ExportRobustnessOptions _exportOptions;

    public IndexModel(
        SchemaDiscoveryService schemaDiscoveryService,
        ErdGenerationService erdGenerationService,
        IOptions<ExportRobustnessOptions> exportOptions)
    {
        _schemaDiscoveryService = schemaDiscoveryService ?? throw new ArgumentNullException(nameof(schemaDiscoveryService));
        _erdGenerationService = erdGenerationService ?? throw new ArgumentNullException(nameof(erdGenerationService));
        _exportOptions = exportOptions.Value;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty]
    public List<string> SelectedTableIds { get; set; } = [];

    [BindProperty(SupportsGet = true)]
    public string[] SelectedSchemas { get; set; } = [];

    [BindProperty(SupportsGet = true)]
    public bool SchemaSelectionSubmitted { get; set; }

    public SchemaSelectionViewModel? SchemaSelection { get; private set; }

    [BindProperty]
    public bool IncludeExplicitFKs { get; set; } = true;

    [BindProperty]
    public bool IncludeSuggestedRelationships { get; set; }

    [BindProperty]
    public string ExportFormat { get; set; } = "Both";

    public IReadOnlyList<SchemaTableModel> AvailableTables { get; private set; } = [];

    public string? DatabaseName { get; private set; }

    public string? ServerName { get; private set; }

    public string? StatusMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostExportAsync(CancellationToken cancellationToken)
    {
        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        await LoadPageModelAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(StatusMessage))
        {
            return Page();
        }

        if (SelectedTableIds.Count == 0)
        {
            StatusMessage = "Please select at least one table to generate the ERD.";
            return Page();
        }

        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            StatusMessage = "Unable to retrieve connection information.";
            return Page();
        }

        using var exportTimeout = ExportExecution.CreateLinkedTimeout(cancellationToken, _exportOptions.SynchronousExportTimeout);
        try
        {
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var baseFileName = $"{SelectedDatabaseName}_ERD_{timestamp}";

            switch (ExportFormat)
            {
                case "SqlDdl":
                    return await GenerateSqlDdlFile(connection, baseFileName, exportTimeout.Token);

                case "Mermaid":
                    return await GenerateMermaidFile(connection, baseFileName, exportTimeout.Token);

                case "Both":
                default:
                    // For "Both", we'll return SQL first and provide a message
                    // In a real implementation, you might use a ZIP file or return multiple files via JavaScript
                    // For now, we'll generate SQL and show a message
                    var sqlContent = await _erdGenerationService.GenerateSqlDdl(
                        connection,
                        SelectedDatabaseName,
                        SelectedTableIds,
                        IncludeExplicitFKs,
                        IncludeSuggestedRelationships,
                        exportTimeout.Token);

                    var mermaidContent = await _erdGenerationService.GenerateMermaidDiagram(
                        connection,
                        SelectedDatabaseName,
                        SelectedTableIds,
                        IncludeExplicitFKs,
                        IncludeSuggestedRelationships,
                        exportTimeout.Token);

                    // Store both in session temporarily for sequential download
                    HttpContext.Session.SetString("ERD_SQL_Content", sqlContent);
                    HttpContext.Session.SetString("ERD_SQL_FileName", $"{baseFileName}.sql");
                    HttpContext.Session.SetString("ERD_Mermaid_Content", mermaidContent);
                    HttpContext.Session.SetString("ERD_Mermaid_FileName", $"{baseFileName}.md");

                    StatusMessage = $"✅ ERD files generated successfully! Tables: {SelectedTableIds.Count}. Use the download buttons below.";
                    return Page();
            }
        }
        catch (OperationCanceledException) when (exportTimeout.IsCancellationRequested)
        {
            StatusMessage = "ERD generation timed out or was canceled.";
            return Page();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error generating ERD: {ex.Message}";
            return Page();
        }
    }

    public IActionResult OnGetDownloadSql()
    {
        var content = HttpContext.Session.GetString("ERD_SQL_Content");
        var fileName = HttpContext.Session.GetString("ERD_SQL_FileName") ?? "ERD.sql";

        if (string.IsNullOrWhiteSpace(content))
        {
            return NotFound("The generated SQL DDL export is empty.");
        }

        var bytes = Encoding.UTF8.GetBytes(content);
        if (bytes.Length == 0)
        {
            return NotFound("The generated SQL DDL export is empty.");
        }

        return File(bytes, "text/plain", fileName);
    }

    public IActionResult OnGetDownloadMermaid()
    {
        var content = HttpContext.Session.GetString("ERD_Mermaid_Content");
        var fileName = HttpContext.Session.GetString("ERD_Mermaid_FileName") ?? "ERD.md";

        if (string.IsNullOrWhiteSpace(content))
        {
            return NotFound("The generated Mermaid export is empty.");
        }

        var bytes = Encoding.UTF8.GetBytes(content);
        if (bytes.Length == 0)
        {
            return NotFound("The generated Mermaid export is empty.");
        }

        return File(bytes, "text/markdown", fileName);
    }

    private async Task<IActionResult> GenerateSqlDdlFile(
        ConnectionSessionModel connection,
        string baseFileName,
        CancellationToken cancellationToken)
    {
        var content = await _erdGenerationService.GenerateSqlDdl(
            connection,
            SelectedDatabaseName!,
            SelectedTableIds,
            IncludeExplicitFKs,
            IncludeSuggestedRelationships,
            cancellationToken);

        var bytes = Encoding.UTF8.GetBytes(content);
        return File(bytes, "text/plain", $"{baseFileName}.sql");
    }

    private async Task<IActionResult> GenerateMermaidFile(
        ConnectionSessionModel connection,
        string baseFileName,
        CancellationToken cancellationToken)
    {
        var content = await _erdGenerationService.GenerateMermaidDiagram(
            connection,
            SelectedDatabaseName!,
            SelectedTableIds,
            IncludeExplicitFKs,
            IncludeSuggestedRelationships,
            cancellationToken);

        var bytes = Encoding.UTF8.GetBytes(content);
        return File(bytes, "text/markdown", $"{baseFileName}.md");
    }

    private async Task LoadPageModelAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            StatusMessage = "Connect to a database server first.";
            AvailableTables = [];
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Erd))
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} ERD generation is not available in this release yet.";
            AvailableTables = [];
            return;
        }

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (connection.SelectedDatabaseName != SelectedDatabaseName)
        {
            HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
        }

        ServerName = connection.ServerName;
        DatabaseName = SelectedDatabaseName;

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            StatusMessage = "Select a database to continue.";
            AvailableTables = [];
            return;
        }

        try
        {
            var discoveredTables = await _schemaDiscoveryService.DiscoverTablesAsync(
                connection,
                SelectedDatabaseName,
                cancellationToken);
            if (DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType))
            {
                var availableSchemas = await _schemaDiscoveryService.DiscoverSchemaScopesAsync(
                    connection,
                    SelectedDatabaseName,
                    cancellationToken);
                var selectedSchemas = SchemaScopeCodec.ResolveSelection(
                    SelectedSchemas,
                    availableSchemas,
                    connection.SelectedSchemaScope,
                    SchemaSelectionSubmitted).ToArray();
                HttpContext.Session.SetSchemaScopes(selectedSchemas, availableSchemas);
                SelectedSchemas = selectedSchemas;
                var selectedSet = new HashSet<string>(selectedSchemas, StringComparer.OrdinalIgnoreCase);
                AvailableTables = discoveredTables
                    .Where(table => selectedSet.Contains(table.SchemaName))
                    .ToArray();
                SchemaSelection = new SchemaSelectionViewModel
                {
                    ProviderType = connection.ProviderType,
                    AvailableSchemas = availableSchemas,
                    SelectedSchemas = selectedSchemas,
                    ControlId = "erd-schema-selection",
                    ApplyButtonText = "Apply schema filter"
                };
            }
            else
            {
                AvailableTables = discoveredTables;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading tables: {ex.Message}";
            AvailableTables = [];
        }
    }

}
