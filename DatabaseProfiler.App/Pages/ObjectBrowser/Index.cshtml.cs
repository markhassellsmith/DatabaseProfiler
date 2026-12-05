using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.ObjectBrowser;

public class IndexModel : PageModel
{
    private readonly SchemaDiscoveryService _schemaDiscoveryService;

    public IndexModel(SchemaDiscoveryService schemaDiscoveryService)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    public SchemaBrowserViewModel ViewModel { get; private set; } = new();

    public bool IsAccessProvider { get; private set; }

    public bool IsOracleProvider { get; private set; }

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

    private async Task LoadPageModelAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        IsAccessProvider = connection?.ProviderType == DatabaseProviderType.MicrosoftAccess;
        IsOracleProvider = connection?.ProviderType == DatabaseProviderType.Oracle;
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            ViewModel = new SchemaBrowserViewModel();
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.ObjectBrowser))
        {
            ViewModel = new SchemaBrowserViewModel();
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} object browsing is not available in this release yet.";
            return;
        }

        SelectedDatabaseName ??= connection.SelectedDatabaseName;
        if (connection.SelectedDatabaseName != SelectedDatabaseName)
        {
            HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
        }

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            ViewModel = new SchemaBrowserViewModel();
            StatusMessage = "Select a database to continue.";
            return;
        }

        try
        {
            var discovery = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(connection, SelectedDatabaseName, cancellationToken);
            ViewModel = discovery;
            IsAccessProvider = connection.ProviderType == DatabaseProviderType.MicrosoftAccess;
            HttpContext.Session.SetConnection(connection);
            StatusMessage = null;
        }
        catch (DatabaseMetadataProviderException ex)
        {
            ViewModel = new SchemaBrowserViewModel();
            StatusMessage = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            ViewModel = new SchemaBrowserViewModel();
            StatusMessage = ex.Message;
        }
    }
}
