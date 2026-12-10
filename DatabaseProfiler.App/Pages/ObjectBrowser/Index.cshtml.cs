using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.AspNetCore.Mvc;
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

    [BindProperty(SupportsGet = true)]
    public string? SelectedSchemaScope { get; set; }

    [BindProperty(SupportsGet = true)]
    public string[] SelectedSchemas { get; set; } = [];

    [BindProperty(SupportsGet = true)]
    public bool SchemaSelectionSubmitted { get; set; }

    public IReadOnlyList<string> AvailableSchemas { get; private set; } = [];

    public SchemaSelectionViewModel? SchemaSelection { get; private set; }

    public SchemaBrowserViewModel ViewModel { get; private set; } = new();

    public bool IsAccessProvider { get; private set; }

    public bool IsOracleProvider { get; private set; }

    public bool SupportsObjectSchemas { get; private set; }

    public string? ProviderDisplayName { get; private set; }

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
        SupportsObjectSchemas = connection is not null && DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType);
        ProviderDisplayName = connection is null ? null : DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);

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

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (!string.Equals(connection.SelectedDatabaseName, SelectedDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
            connection.SelectedDatabaseName = SelectedDatabaseName;
            connection.SelectedSchemaScope = null;
        }

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            ViewModel = new SchemaBrowserViewModel();
            StatusMessage = "Select a database to continue.";
            return;
        }

        try
        {
            if (SupportsObjectSchemas)
            {
                AvailableSchemas = await _schemaDiscoveryService.DiscoverSchemaScopesAsync(connection, SelectedDatabaseName, cancellationToken);
                SelectedSchemas = SchemaScopeCodec.ResolveSelection(
                    SelectedSchemas,
                    AvailableSchemas,
                    string.IsNullOrWhiteSpace(SelectedSchemaScope) ? connection.SelectedSchemaScope : SelectedSchemaScope,
                    SchemaSelectionSubmitted).ToArray();

                HttpContext.Session.SetSchemaScopes(SelectedSchemas, AvailableSchemas);
                SelectedSchemaScope = HttpContext.Session.GetConnection()?.SelectedSchemaScope;
                connection.SelectedSchemaScope = SelectedSchemaScope;

                var applyScopeToDiscovery = AvailableSchemas.Count > 0
                    && SelectedSchemas.Length > 0
                    && SelectedSchemas.Length < AvailableSchemas.Count;

                var discovery = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(
                    connection,
                    SelectedDatabaseName,
                    applyScopeToDiscovery ? SelectedSchemas : null,
                    cancellationToken);

                ViewModel = connection.ProviderType == DatabaseProviderType.SqlServer
                    ? discovery
                    : ApplySchemaScopeFilter(discovery, SelectedSchemas);

                SchemaSelection = new SchemaSelectionViewModel
                {
                    ProviderType = connection.ProviderType,
                    AvailableSchemas = AvailableSchemas,
                    SelectedSchemas = SelectedSchemas,
                    ControlId = "object-browser-schema-selection",
                    ApplyButtonText = "Apply schema filter"
                };
            }
            else
            {
                var discovery = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(connection, SelectedDatabaseName, cancellationToken);
                SelectedSchemaScope = null;
                SelectedSchemas = [];
                AvailableSchemas = [];
                SchemaSelection = null;
                ViewModel = discovery;
                connection.SelectedSchemaScope = null;
            }

            IsAccessProvider = connection.ProviderType == DatabaseProviderType.MicrosoftAccess;
            SupportsObjectSchemas = DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType);
            ProviderDisplayName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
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

    private static SchemaBrowserViewModel ApplySchemaScopeFilter(SchemaBrowserViewModel model, IReadOnlyCollection<string> selectedScopes)
    {
        var selectedSchemaSet = new HashSet<string>(selectedScopes, StringComparer.OrdinalIgnoreCase);
        var tables = model.Tables.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var views = model.Views.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var functions = model.Functions.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var storedProcedures = model.StoredProcedures.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var userDefinedTypes = model.UserDefinedTypes.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var objectLevelTriggers = model.ObjectLevelTriggers.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var databaseLevelTriggers = model.DatabaseLevelTriggers.ToArray();
        var serverLevelTriggers = model.ServerLevelTriggers.ToArray();

        return new SchemaBrowserViewModel
        {
            ServerName = model.ServerName,
            DatabaseName = model.DatabaseName,
            ColumnCount = model.ColumnCount,
            SelectedTableSchemaName = model.SelectedTableSchemaName,
            SelectedTableName = model.SelectedTableName,
            FunctionCount = functions.Length,
            StoredProcedureCount = storedProcedures.Length,
            TableCount = tables.Length,
            Columns = model.Columns,
            Functions = functions,
            StoredProcedures = storedProcedures,
            Tables = tables,
            Views = views,
            ViewCount = views.Length,
            UserDefinedTypes = userDefinedTypes,
            UserDefinedTypeCount = userDefinedTypes.Length,
            ObjectLevelTriggers = objectLevelTriggers,
            ObjectLevelTriggerCount = objectLevelTriggers.Length,
            DatabaseLevelTriggers = databaseLevelTriggers,
            DatabaseLevelTriggerCount = databaseLevelTriggers.Length,
            ServerLevelTriggers = serverLevelTriggers,
            ServerLevelTriggerCount = serverLevelTriggers.Length,
            AccessForms = model.AccessForms,
            AccessReports = model.AccessReports
        };
    }
}
