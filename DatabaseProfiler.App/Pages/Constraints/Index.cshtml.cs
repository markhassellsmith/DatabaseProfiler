using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Reporting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Constraints;

public class IndexModel : PageModel
{
    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly ConstraintReportService _reportService;

    public IndexModel(SchemaDiscoveryService schemaDiscoveryService, ConstraintReportService reportService)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
        _reportService = reportService;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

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

        SelectedDatabaseName ??= connection.SelectedDatabaseName;
        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            return BadRequest("No database selected.");
        }

        try
        {
            var constraints = await _schemaDiscoveryService.DiscoverConstraintsAsync(connection, SelectedDatabaseName, cancellationToken);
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

        SelectedDatabaseName ??= connection.SelectedDatabaseName;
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

        // Load all constraints
        try
        {
            ViewModel = await _schemaDiscoveryService.DiscoverConstraintsAsync(connection, SelectedDatabaseName, cancellationToken);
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

