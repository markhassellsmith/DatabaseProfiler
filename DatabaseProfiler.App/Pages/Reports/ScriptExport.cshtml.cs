using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Models.Reporting;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Reporting;
using DatabaseProfiler.App.Services.Scripting;
using DatabaseProfiler.App.Services.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Pages.Reports;

public class ScriptExportModel : PageModel
{
    private const string AnonymousSettingsScopeCookie = "DatabaseProfiler.AnonymousSettingsScope";
    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly ScriptExportService _scriptExportService;
    private readonly IUserSettingsStore _settingsStore;
    private readonly ExportRobustnessOptions _exportOptions;

    public ScriptExportModel(
        SchemaDiscoveryService schemaDiscoveryService,
        ScriptExportService scriptExportService,
        IUserSettingsStore settingsStore,
        IOptions<ExportRobustnessOptions> exportOptions)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
        _scriptExportService = scriptExportService;
        _settingsStore = settingsStore;
        _exportOptions = exportOptions.Value;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty]
    public string[] SelectedObjectValues { get; set; } = [];

    [BindProperty]
    public ScriptDialectOption ScriptTargetDialect { get; set; } = ScriptDialectOption.UseCurrentlySelectedProvider;

    [BindProperty(SupportsGet = true)]
    public string[] SelectedSchemas { get; set; } = [];

    [BindProperty(SupportsGet = true)]
    public bool SchemaSelectionSubmitted { get; set; }

    public SchemaSelectionViewModel? SchemaSelection { get; private set; }

    public SchemaBrowserViewModel Browser { get; private set; } = new();

    public string? DatabaseName { get; private set; }

    public string? ServerName { get; private set; }

    public string? StatusMessage { get; private set; }

    public int ViewCount { get; private set; }

    public int StoredProcedureCount { get; private set; }

    public int FunctionCount { get; private set; }

    public int UserDefinedTypeCount { get; private set; }

    public bool IsAccessProvider { get; private set; }

    public bool HasSelection => SelectedObjectValues.Length > 0;

    public bool IsSelected(string selectionValue) => SelectedObjectValues.Contains(selectionValue, StringComparer.OrdinalIgnoreCase);

    public string CreateTableSelectionValue(SchemaTableModel table) => $"Table|{table.SelectionValue}";

    public string CreateObjectSelectionValue(string objectKind, string schemaName, string objectName) => $"{objectKind}|{schemaName}|{objectName}";

    public string CreateTriggerSelectionValue(SchemaTriggerModel trigger)
    {
        return $"Trigger|{trigger.SchemaName}|{trigger.TableName}|{trigger.Name}|{trigger.TriggerScope}";
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostGenerateAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(StatusMessage))
        {
            return ExportError(StatusMessage);
        }

        if (!HasSelection)
        {
            StatusMessage = "Select at least one object kind before generating the ZIP package.";
            return ExportError(StatusMessage);
        }

        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(DatabaseName))
        {
            StatusMessage = "Connect to a database server and select a database first.";
            return ExportError(StatusMessage);
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.ScriptExport))
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} script export is not available in this release yet.";
            return ExportError(StatusMessage);
        }

        using var exportTimeout = ExportExecution.CreateLinkedTimeout(cancellationToken, _exportOptions.SynchronousExportTimeout);
        try
        {
            var export = await _scriptExportService.GenerateZipAsync(
                connection,
                DatabaseName,
                SelectedObjectValues,
                ScriptTargetDialect,
                exportTimeout.Token);

            return File(export.Content, export.ContentType, export.FileName);
        }
        catch (DatabaseMetadataProviderException ex)
        {
            StatusMessage = ex.Message;
            return ExportError(StatusMessage);
        }
        catch (InvalidOperationException ex)
        {
            StatusMessage = ex.Message;
            return ExportError(StatusMessage);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Script export was canceled.";
            return ExportError(StatusMessage, StatusCodes.Status499ClientClosedRequest);
        }
    }

    private async Task LoadPageModelAsync(CancellationToken cancellationToken)
    {
        if (HttpMethods.IsGet(Request.Method))
        {
            ScriptTargetDialect = _settingsStore.Load(GetOrCreateUserScopeId()).ScriptDialect;
        }

        var connection = HttpContext.Session.GetConnection();
        IsAccessProvider = connection?.ProviderType == DatabaseProviderType.MicrosoftAccess;
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            Browser = new SchemaBrowserViewModel();
            ServerName = null;
            DatabaseName = null;
            ViewCount = 0;
            StoredProcedureCount = 0;
            FunctionCount = 0;
            UserDefinedTypeCount = 0;
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.ScriptExport))
        {
            Browser = new SchemaBrowserViewModel();
            ServerName = connection.ServerName;
            DatabaseName = null;
            ViewCount = 0;
            StoredProcedureCount = 0;
            FunctionCount = 0;
            UserDefinedTypeCount = 0;
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} script export is not available in this release yet.";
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
            ViewCount = 0;
            StoredProcedureCount = 0;
            FunctionCount = 0;
            UserDefinedTypeCount = 0;
            StatusMessage = "Select a database to continue.";
            return;
        }

        try
        {
            var browser = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(connection, SelectedDatabaseName, cancellationToken);
            IsAccessProvider = connection.ProviderType == DatabaseProviderType.MicrosoftAccess;
            if (DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType))
            {
                var availableSchemas = SchemaDiscoveryService.CollectSchemaScopes(browser);
                SelectedSchemas = SchemaScopeCodec.ResolveSelection(
                    SelectedSchemas,
                    availableSchemas,
                    connection.SelectedSchemaScope,
                    SchemaSelectionSubmitted).ToArray();
                HttpContext.Session.SetSchemaScopes(SelectedSchemas, availableSchemas);
                Browser = ApplySchemaFilter(browser, SelectedSchemas);
                SchemaSelection = new SchemaSelectionViewModel
                {
                    ProviderType = connection.ProviderType,
                    AvailableSchemas = availableSchemas,
                    SelectedSchemas = SelectedSchemas,
                    ControlId = "script-export-schema-selection",
                    ApplyButtonText = "Apply schema filter"
                };
            }
            else
            {
                Browser = browser;
            }

            ViewCount = Browser.ViewCount;
            StoredProcedureCount = Browser.StoredProcedureCount;
            FunctionCount = Browser.FunctionCount;
            UserDefinedTypeCount = Browser.UserDefinedTypeCount;
        }
        catch (DatabaseMetadataProviderException ex)
        {
            Browser = new SchemaBrowserViewModel();
            ViewCount = 0;
            StoredProcedureCount = 0;
            FunctionCount = 0;
            UserDefinedTypeCount = 0;
            StatusMessage = ex.Message;
            return;
        }
        catch (InvalidOperationException ex)
        {
            Browser = new SchemaBrowserViewModel();
            ViewCount = 0;
            StoredProcedureCount = 0;
            FunctionCount = 0;
            UserDefinedTypeCount = 0;
            StatusMessage = ex.Message;
            return;
        }

        SelectedObjectValues = SelectedObjectValues
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        StatusMessage = null;
    }

    private IActionResult ExportError(string message, int statusCode = StatusCodes.Status400BadRequest)
    {
        return string.Equals(Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase)
            ? StatusCode(statusCode, message)
            : Page();
    }

    private static SchemaBrowserViewModel ApplySchemaFilter(
        SchemaBrowserViewModel browser,
        IReadOnlyCollection<string> selectedSchemas)
    {
        var selectedSet = new HashSet<string>(selectedSchemas, StringComparer.OrdinalIgnoreCase);
        var tables = browser.Tables.Where(item => selectedSet.Contains(item.SchemaName)).ToArray();
        var views = browser.Views.Where(item => selectedSet.Contains(item.SchemaName)).ToArray();
        var storedProcedures = browser.StoredProcedures.Where(item => selectedSet.Contains(item.SchemaName)).ToArray();
        var functions = browser.Functions.Where(item => selectedSet.Contains(item.SchemaName)).ToArray();
        var userDefinedTypes = browser.UserDefinedTypes.Where(item => selectedSet.Contains(item.SchemaName)).ToArray();
        var objectLevelTriggers = browser.ObjectLevelTriggers.Where(item => selectedSet.Contains(item.SchemaName)).ToArray();

        return new SchemaBrowserViewModel
        {
            ServerName = browser.ServerName,
            DatabaseName = browser.DatabaseName,
            Tables = tables,
            TableCount = tables.Length,
            Views = views,
            ViewCount = views.Length,
            StoredProcedures = storedProcedures,
            StoredProcedureCount = storedProcedures.Length,
            Functions = functions,
            FunctionCount = functions.Length,
            UserDefinedTypes = userDefinedTypes,
            UserDefinedTypeCount = userDefinedTypes.Length,
            ObjectLevelTriggers = objectLevelTriggers,
            ObjectLevelTriggerCount = objectLevelTriggers.Length,
            DatabaseLevelTriggers = browser.DatabaseLevelTriggers,
            DatabaseLevelTriggerCount = browser.DatabaseLevelTriggerCount,
            ServerLevelTriggers = browser.ServerLevelTriggers,
            ServerLevelTriggerCount = browser.ServerLevelTriggerCount
        };
    }

    private string GetOrCreateUserScopeId()
    {
        if (User.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(User.Identity.Name))
        {
            return $"auth:{User.Identity.Name}";
        }

        if (Request.Cookies.TryGetValue(AnonymousSettingsScopeCookie, out var existingScopeId)
            && Guid.TryParse(existingScopeId, out _))
        {
            return $"anon:{existingScopeId}";
        }

        var generatedScopeId = Guid.NewGuid().ToString("N");
        Response.Cookies.Append(AnonymousSettingsScopeCookie, generatedScopeId, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddYears(2)
        });

        return $"anon:{generatedScopeId}";
    }
}
