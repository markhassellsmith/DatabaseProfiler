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
    private const string AllSchemasOptionValue = "__all";

    private readonly SchemaDiscoveryService _schemaDiscoveryService;

    public IndexModel(SchemaDiscoveryService schemaDiscoveryService)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedSchemaScope { get; set; }

    public SchemaBrowserViewModel ViewModel { get; private set; } = new();

    public SelectList SchemaScopes { get; private set; } = new(Array.Empty<SelectListItem>(), "Value", "Text");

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

        SelectedDatabaseName ??= connection.SelectedDatabaseName;
        if (!string.Equals(connection.SelectedDatabaseName, SelectedDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
            connection.SelectedDatabaseName = SelectedDatabaseName;
            connection.SelectedSchemaScope = null;
        }

        if (SupportsObjectSchemas && string.IsNullOrWhiteSpace(SelectedSchemaScope))
        {
            SelectedSchemaScope = connection.SelectedSchemaScope;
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

            if (SupportsObjectSchemas)
            {
                var schemaScopes = CollectSchemaScopes(discovery);
                var normalizedSchemaScope = NormalizeSelectedSchemaScope(SelectedSchemaScope, schemaScopes);

                SelectedSchemaScope = normalizedSchemaScope is null ? AllSchemasOptionValue : normalizedSchemaScope;
                SchemaScopes = BuildSchemaScopeSelectList(schemaScopes, SelectedSchemaScope);
                ViewModel = ApplySchemaScopeFilter(discovery, normalizedSchemaScope);
                connection.SelectedSchemaScope = normalizedSchemaScope;
            }
            else
            {
                SelectedSchemaScope = null;
                SchemaScopes = new SelectList(Array.Empty<SelectListItem>(), "Value", "Text");
                ViewModel = discovery;
                connection.SelectedSchemaScope = null;
            }

            IsAccessProvider = connection.ProviderType == DatabaseProviderType.MicrosoftAccess;
            SupportsObjectSchemas = DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType);
            ProviderDisplayName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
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

    private static IReadOnlyList<string> CollectSchemaScopes(SchemaBrowserViewModel model)
    {
        var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var schema in model.Tables.Select(table => table.SchemaName)
                     .Concat(model.Views.Select(item => item.SchemaName))
                     .Concat(model.Functions.Select(item => item.SchemaName))
                     .Concat(model.StoredProcedures.Select(item => item.SchemaName))
                     .Concat(model.UserDefinedTypes.Select(item => item.SchemaName)))
        {
            if (!string.IsNullOrWhiteSpace(schema))
            {
                scopes.Add(schema);
            }
        }

        return scopes.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? NormalizeSelectedSchemaScope(string? selectedScope, IReadOnlyList<string> availableScopes)
    {
        if (string.IsNullOrWhiteSpace(selectedScope)
            || string.Equals(selectedScope, AllSchemasOptionValue, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return availableScopes.FirstOrDefault(scope => string.Equals(scope, selectedScope, StringComparison.OrdinalIgnoreCase));
    }

    private static SelectList BuildSchemaScopeSelectList(IReadOnlyList<string> scopes, string? selectedScope)
    {
        var items = new List<SelectListItem>
        {
            new("All schemas", AllSchemasOptionValue)
        };

        items.AddRange(scopes.Select(scope => new SelectListItem(scope, scope)));
        return new SelectList(items, "Value", "Text", selectedScope ?? AllSchemasOptionValue);
    }

    private static SchemaBrowserViewModel ApplySchemaScopeFilter(SchemaBrowserViewModel model, string? selectedScope)
    {
        if (string.IsNullOrWhiteSpace(selectedScope))
        {
            return model;
        }

        var tables = model.Tables.Where(item => string.Equals(item.SchemaName, selectedScope, StringComparison.OrdinalIgnoreCase)).ToArray();
        var views = model.Views.Where(item => string.Equals(item.SchemaName, selectedScope, StringComparison.OrdinalIgnoreCase)).ToArray();
        var functions = model.Functions.Where(item => string.Equals(item.SchemaName, selectedScope, StringComparison.OrdinalIgnoreCase)).ToArray();
        var storedProcedures = model.StoredProcedures.Where(item => string.Equals(item.SchemaName, selectedScope, StringComparison.OrdinalIgnoreCase)).ToArray();
        var userDefinedTypes = model.UserDefinedTypes.Where(item => string.Equals(item.SchemaName, selectedScope, StringComparison.OrdinalIgnoreCase)).ToArray();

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
            AccessForms = model.AccessForms,
            AccessReports = model.AccessReports
        };
    }
}
