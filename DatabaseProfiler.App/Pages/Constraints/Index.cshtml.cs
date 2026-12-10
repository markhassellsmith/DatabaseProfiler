using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Reporting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Pages.Constraints;

public class IndexModel : PageModel
{
    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly ConstraintReportService _reportService;
    private readonly ExportRobustnessOptions _exportOptions;

    public IndexModel(SchemaDiscoveryService schemaDiscoveryService, ConstraintReportService reportService, IOptions<ExportRobustnessOptions> exportOptions)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
        _reportService = reportService;
        _exportOptions = exportOptions.Value;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string[] SelectedSchemas { get; set; } = [];

    [BindProperty(SupportsGet = true)]
    public bool SchemaSelectionSubmitted { get; set; }

    public SchemaSelectionViewModel? SchemaSelection { get; private set; }

    public ConstraintBrowserViewModel? ViewModel { get; private set; }

    public string? StatusMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostExportAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            return BadRequest("No database connection found.");
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Constraints))
        {
            return BadRequest("Constraint export is not supported for this provider.");
        }

        SelectedDatabaseName = ConnectionSessionState.ResolveDatabaseName(SelectedDatabaseName, connection.SelectedDatabaseName);
        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            return BadRequest("No database selected. Return to the Databases page and select a database.");
        }

        using var exportTimeout = ExportExecution.CreateLinkedTimeout(cancellationToken, _exportOptions.SynchronousExportTimeout);
        try
        {
            var constraints = await _schemaDiscoveryService.DiscoverConstraintsAsync(connection, SelectedDatabaseName, exportTimeout.Token);

            if (DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType))
            {
                var availableSchemas = await _schemaDiscoveryService.DiscoverSchemaScopesAsync(
                    connection,
                    SelectedDatabaseName,
                    exportTimeout.Token);
                var selectedSchemas = SchemaScopeCodec.ResolveSelection(
                    SelectedSchemas,
                    availableSchemas,
                    connection.SelectedSchemaScope,
                    SchemaSelectionSubmitted).ToArray();
                var selectedSet = new HashSet<string>(selectedSchemas, StringComparer.OrdinalIgnoreCase);

                constraints = new ConstraintBrowserViewModel
                {
                    ServerName = constraints.ServerName,
                    DatabaseName = constraints.DatabaseName,
                    Constraints = constraints.Constraints
                        .Where(item => selectedSet.Contains(item.SchemaName))
                        .ToArray()
                };
            }

            if (constraints?.Constraints == null || constraints.Constraints.Count == 0)
            {
                return BadRequest("No constraints to export.");
            }

            var result = _reportService.GenerateExcelReport(constraints, connection.ServerName, SelectedDatabaseName);
            return File(result.Content, result.ContentType, result.FileName);
        }
        catch (DatabaseMetadataProviderException ex)
        {
            return BadRequest($"Database error: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest($"Operation error: {ex.Message}");
        }
        catch (OperationCanceledException) when (exportTimeout.IsCancellationRequested)
        {
            return StatusCode(499, "Constraint export timed out or was canceled.");
        }
        catch (Exception ex)
        {
            return BadRequest($"Export failed: {ex.Message}");
        }
    }

    private async Task LoadPageModelAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            ViewModel = null;
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Constraints))
        {
            ViewModel = null;
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} constraint browsing is not available in this release yet.";
            return;
        }

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (connection.SelectedDatabaseName != SelectedDatabaseName)
        {
            HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
        }

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            ViewModel = null;
            StatusMessage = "Select a database to continue.";
            return;
        }

        try
        {
            var discovered = await _schemaDiscoveryService.DiscoverConstraintsAsync(connection, SelectedDatabaseName, cancellationToken);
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
                ViewModel = new ConstraintBrowserViewModel
                {
                    ServerName = discovered.ServerName,
                    DatabaseName = discovered.DatabaseName,
                    Constraints = discovered.Constraints
                        .Where(item => selectedSet.Contains(item.SchemaName))
                        .ToArray()
                };
                SchemaSelection = new SchemaSelectionViewModel
                {
                    ProviderType = connection.ProviderType,
                    AvailableSchemas = availableSchemas,
                    SelectedSchemas = selectedSchemas,
                    ControlId = "constraint-schema-selection",
                    ApplyButtonText = "Apply schema filter"
                };
            }
            else
            {
                ViewModel = discovered;
            }

            StatusMessage = null;
        }
        catch (DatabaseMetadataProviderException ex)
        {
            ViewModel = null;
            StatusMessage = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            ViewModel = null;
            StatusMessage = ex.Message;
        }
    }

}

