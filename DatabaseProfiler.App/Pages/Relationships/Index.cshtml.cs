using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Reporting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Pages.Relationships;

public class IndexModel : PageModel
{
    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly RelationshipReportService _relationshipReportService;
    private readonly ExportRobustnessOptions _exportOptions;

    public IndexModel(
        SchemaDiscoveryService schemaDiscoveryService,
        RelationshipReportService relationshipReportService,
        IOptions<ExportRobustnessOptions> exportOptions)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
        _relationshipReportService = relationshipReportService;
        _exportOptions = exportOptions.Value;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool ShowHighConfidence { get; set; } = true;

    [BindProperty(SupportsGet = true)]
    public bool ShowMediumConfidence { get; set; } = false;

    [BindProperty(SupportsGet = true)]
    public string[] SelectedSchemas { get; set; } = [];

    [BindProperty(SupportsGet = true)]
    public bool SchemaSelectionSubmitted { get; set; }

    public SchemaSelectionViewModel? SchemaSelection { get; private set; }

    public RelationshipBrowserViewModel? ViewModel { get; private set; }

    public string? StatusMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostExportAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            StatusMessage = "Connect to a database server first.";
            return Page();
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Relationships))
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} relationship reporting is not available in this release yet.";
            return Page();
        }

        var databaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            StatusMessage = "Select a database to continue.";
            return Page();
        }

        // Discover relationships
        RelationshipBrowserViewModel viewModel;
        using var exportTimeout = ExportExecution.CreateLinkedTimeout(cancellationToken, _exportOptions.SynchronousExportTimeout);
        try
        {
            viewModel = await _schemaDiscoveryService.DiscoverRelationshipsAsync(connection, databaseName, exportTimeout.Token);
        }
        catch (DatabaseMetadataProviderException ex)
        {
            StatusMessage = ex.Message;
            return Page();
        }
        catch (InvalidOperationException ex)
        {
            StatusMessage = ex.Message;
            return Page();
        }
        catch (OperationCanceledException) when (exportTimeout.IsCancellationRequested)
        {
            StatusMessage = "Relationship export timed out or was canceled.";
            return Page();
        }

        // Apply confidence filter to suggested relationships
        var filteredRelationships = viewModel.Relationships.Where(r =>
        {
            if (r.Type == RelationshipType.Explicit)
                return true; // Always show explicit relationships

            // Filter suggested relationships by confidence
            if (r.Confidence == ConfidenceLevel.High && ShowHighConfidence)
                return true;
            if (r.Confidence == ConfidenceLevel.Medium && ShowMediumConfidence)
                return true;

            return false;
        }).ToList();

        // Create filtered view model for export
        var filteredViewModel = new RelationshipBrowserViewModel
        {
            Relationships = filteredRelationships
        };

        // Generate Excel report
        var result = _relationshipReportService.GenerateExcelReport(
            filteredViewModel,
            connection.ServerName,
            databaseName);

        return File(result.Content, result.ContentType, result.FileName);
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

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Relationships))
        {
            ViewModel = null;
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} relationship browsing is not available in this release yet.";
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
            var discovered = await _schemaDiscoveryService.DiscoverRelationshipsAsync(connection, SelectedDatabaseName, cancellationToken);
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
                var filteredRelationships = discovered.Relationships
                    .Where(item => selectedSet.Contains(item.ParentSchema) || selectedSet.Contains(item.ChildSchema))
                    .ToList();

                SchemaSelection = new SchemaSelectionViewModel
                {
                    ProviderType = connection.ProviderType,
                    AvailableSchemas = availableSchemas,
                    SelectedSchemas = selectedSchemas,
                    ControlId = "relationship-schema-selection",
                    ApplyButtonText = "Apply schema filter"
                };
                ViewModel = new RelationshipBrowserViewModel { Relationships = filteredRelationships };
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
