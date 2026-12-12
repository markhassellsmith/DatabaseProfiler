using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Databases;

public class IndexModel : PageModel
{
    private readonly IDatabaseMetadataProviderResolver _providerResolver;
    private readonly SchemaDiscoveryService _schemaDiscoveryService;

    public IndexModel(IDatabaseMetadataProviderResolver providerResolver, SchemaDiscoveryService schemaDiscoveryService)
    {
        _providerResolver = providerResolver;
        _schemaDiscoveryService = schemaDiscoveryService;
    }

    [BindProperty]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty]
    public string[] SelectedSchemas { get; set; } = [];

    public IReadOnlyList<string> AvailableSchemas { get; private set; } = [];

    public SchemaSelectionViewModel? SchemaSelection { get; private set; }

    public bool SupportsObjectSchemas { get; private set; }

    public bool ShowSchemaSelection { get; private set; }

    [TempData]
    public string? ConnectedServerName { get; set; }

    [TempData]
    public string? ConnectionStatus { get; set; }

    public SelectList DatabaseNames { get; private set; } = default!;

    public string DatabaseSelectionLabel { get; private set; } = "Select a database from the connected server:";

    public string StatusMessage { get; private set; } = "Ready to load databases.";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadDatabasesAsync(cancellationToken);

        var connection = HttpContext.Session.GetConnection();
        if (connection is null)
        {
            return;
        }

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            return;
        }

        SupportsObjectSchemas = DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType);
        if (!SupportsObjectSchemas)
        {
            return;
        }

        var schemasLoaded = await LoadSchemasAsync(connection, cancellationToken);
        if (!schemasLoaded || AvailableSchemas.Count == 0)
        {
            return;
        }

        ShowSchemaSelection = true;
        SelectedSchemas = connection.SchemaScopeIsInitialized
            ? SchemaScopeCodec.ResolveSelection(
                Array.Empty<string>(),
                AvailableSchemas,
                connection.SelectedSchemaScope,
                selectionWasSubmitted: false).ToArray()
            : AvailableSchemas.ToArray();
        BuildSchemaSelection(connection.ProviderType, forceExpanded: !connection.SchemaScopeIsInitialized);
        StatusMessage = "Choose one or more schemas, then apply the selection to continue.";
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadDatabasesAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            StatusMessage = "Select a database to continue.";
            return Page();
        }

        var connection = HttpContext.Session.GetConnection();
        if (connection is null)
        {
            return Page();
        }

        HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
        connection = HttpContext.Session.GetConnection() ?? connection;
        SupportsObjectSchemas = DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType);
        if (!SupportsObjectSchemas)
        {
            HttpContext.Session.SetSchemaScopes(Array.Empty<string>());
            return RedirectToPage("/ObjectBrowser/Index", new { selectedDatabaseName = SelectedDatabaseName });
        }

        var schemasLoaded = await LoadSchemasAsync(connection, cancellationToken);
        if (!schemasLoaded)
        {
            return Page();
        }

        if (AvailableSchemas.Count == 0)
        {
            StatusMessage = $"No schemas were discovered in {SelectedDatabaseName}.";
            return Page();
        }

        ShowSchemaSelection = true;
        SelectedSchemas = connection.SchemaScopeIsInitialized
            ? SchemaScopeCodec.ResolveSelection(
                Array.Empty<string>(),
                AvailableSchemas,
                connection.SelectedSchemaScope,
                selectionWasSubmitted: false).ToArray()
            : AvailableSchemas.ToArray();
        BuildSchemaSelection(connection.ProviderType, forceExpanded: !connection.SchemaScopeIsInitialized);
        StatusMessage = "Choose one or more schemas, then apply the selection to continue.";
        return Page();
    }

    public async Task<IActionResult> OnPostViewObjectsAsync(CancellationToken cancellationToken)
    {
        await LoadDatabasesAsync(cancellationToken);

        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            StatusMessage = "Select a database to continue.";
            return Page();
        }

        HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
        connection = HttpContext.Session.GetConnection() ?? connection;
        SupportsObjectSchemas = DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType);

        if (SupportsObjectSchemas)
        {
            var schemasLoaded = await LoadSchemasAsync(connection, cancellationToken);
            if (!schemasLoaded)
            {
                ShowSchemaSelection = true;
                BuildSchemaSelection(connection.ProviderType, forceExpanded: true);
                return Page();
            }

            var validSchemas = SelectedSchemas
                .Where(schema => AvailableSchemas.Contains(schema, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            HttpContext.Session.SetSchemaScopes(validSchemas, AvailableSchemas);
        }

        return RedirectToPage("/ObjectBrowser/Index", new { selectedDatabaseName = SelectedDatabaseName });
    }

    private async Task LoadDatabasesAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            DatabaseSelectionLabel = "Select a database from the connected server:";
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.DatabaseListing))
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            DatabaseSelectionLabel = "Select a database from the connected server:";
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} database listing is not available in this release yet.";
            return;
        }

        var isAccessProvider = connection.ProviderType == DatabaseProviderType.MicrosoftAccess;
        var isSqliteProvider = connection.ProviderType == DatabaseProviderType.Sqlite;
        var isFileProvider = isAccessProvider || isSqliteProvider;
        DatabaseSelectionLabel = isAccessProvider
            ? "Select a database from the selected Access file:"
            : isSqliteProvider
                ? "Select a database from the selected SQLite file:"
                : "Select a database from the connected server:";
        ConnectedServerName = isAccessProvider
            ? "Selected Access file"
            : isSqliteProvider
                ? SqliteConnectionBuilder.GetDisplayFileName(connection.ServerName)
                : connection.ServerName;

        try
        {
            var provider = _providerResolver.Resolve(connection);
            await provider.CanConnectAsync(connection, cancellationToken);
            var databaseNames = await provider.ListDatabasesAsync(connection, cancellationToken);

            DatabaseNames = new SelectList(databaseNames);
            var displaySource = isSqliteProvider
                ? SqliteConnectionBuilder.GetDisplayFileName(connection.ServerName)
                : connection.ServerName;
            StatusMessage = databaseNames.Count == 0
                ? (isFileProvider
                    ? $"No databases were returned from the selected {(isAccessProvider ? "Access" : "SQLite")} file."
                    : $"No databases were returned from {displaySource}.")
                : (isFileProvider
                    ? $"Found {databaseNames.Count} database{(databaseNames.Count == 1 ? string.Empty : "s")} in the selected {(isAccessProvider ? "Access" : "SQLite")} file."
                    : $"Found {databaseNames.Count} databases from {displaySource}.");
        }
        catch (DatabaseMetadataProviderException ex)
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = isFileProvider
                ? $"Could not load databases from the selected {(isAccessProvider ? "Access" : "SQLite")} file: {ex.Message}"
                : $"Could not load databases from {connection.ServerName}: {ex.Message}";
        }
        catch (InvalidOperationException ex)
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = ex.Message;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = "Database loading was canceled.";
        }
    }

    private async Task<bool> LoadSchemasAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        try
        {
            AvailableSchemas = await _schemaDiscoveryService.DiscoverSchemaScopesAsync(connection, SelectedDatabaseName!, cancellationToken);
            return true;
        }
        catch (DatabaseMetadataProviderException ex)
        {
            AvailableSchemas = [];
            StatusMessage = $"Error loading schemas: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"DatabaseMetadataProviderException in LoadSchemasAsync: {ex}");
            return false;
        }
        catch (InvalidOperationException ex)
        {
            AvailableSchemas = [];
            StatusMessage = $"Error loading schemas: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"InvalidOperationException in LoadSchemasAsync: {ex}");
            return false;
        }
        catch (Exception ex)
        {
            AvailableSchemas = [];
            StatusMessage = $"Unexpected error loading schemas: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"Unexpected exception in LoadSchemasAsync: {ex}");
            return false;
        }
    }

    private void BuildSchemaSelection(DatabaseProviderType providerType, bool forceExpanded = false)
    {
        SchemaSelection = new SchemaSelectionViewModel
        {
            ProviderType = providerType,
            AvailableSchemas = AvailableSchemas,
            SelectedSchemas = SelectedSchemas.Length == 0 ? AvailableSchemas : SelectedSchemas,
            ControlId = "database-schema-selection",
            ApplyButtonText = "View objects",
            ForceExpanded = forceExpanded
        };
    }
}
