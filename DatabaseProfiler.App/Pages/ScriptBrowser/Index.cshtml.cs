using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.ScriptBrowser;

public class IndexModel : PageModel
{
    private const string AnonymousSettingsScopeCookie = "DatabaseProfiler.AnonymousSettingsScope";
    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly IUserSettingsStore _settingsStore;

    public IndexModel(SchemaDiscoveryService schemaDiscoveryService, IUserSettingsStore settingsStore)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
        _settingsStore = settingsStore;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedObjectKind { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedObjectSchemaName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedObjectName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedSchemaScope { get; set; }

    [BindProperty(SupportsGet = true)]
    public string ViewMode { get; set; } = "Summary";

    public ScriptBrowserViewModel ViewModel { get; private set; } = new();

    public string ScriptTargetDialect { get; private set; } = "Use currently selected provider";

    public bool IsTargetingDifferentDialect { get; private set; }

    public bool IsAccessProvider { get; private set; }

    public bool RequiresObjectSchema { get; private set; }

    public bool HasObjectSelectionRequest =>
        !string.IsNullOrWhiteSpace(SelectedObjectKind)
        && !string.IsNullOrWhiteSpace(SelectedObjectName)
        && (!RequiresObjectSchema || !string.IsNullOrWhiteSpace(SelectedObjectSchemaName));

    public bool SupportsSummary => IsAccessProvider
        && (string.Equals(SelectedObjectKind, "Form", StringComparison.OrdinalIgnoreCase)
            || string.Equals(SelectedObjectKind, "Report", StringComparison.OrdinalIgnoreCase));

    public string PageHeading
    {
        get
        {
            if (!IsAccessProvider)
            {
                return "Script Browser";
            }

            var objectKind = ViewModel.ObjectKindLabel;
            if (string.IsNullOrWhiteSpace(objectKind))
            {
                return "Access Object";
            }

            if (SupportsSummary)
            {
                return string.Equals(ViewMode, "Definition", StringComparison.OrdinalIgnoreCase)
                    ? $"{objectKind} Definition"
                    : $"{objectKind} Summary";
            }

            return objectKind switch
            {
                "Query" => "Query Definition",
                "Macro" => "Macro Definition",
                "Module" => "Module Code",
                "Form" => "Form Definition",
                "Report" => "Report Definition",
                _ => $"{objectKind} Definition"
            };
        }
    }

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
        var scriptDialect = _settingsStore.Load(GetOrCreateUserScopeId()).ScriptDialect;
        ScriptTargetDialect = GetScriptTargetDisplayName(scriptDialect, connection?.ProviderType);
        IsTargetingDifferentDialect = connection is not null
            && (scriptDialect == ScriptDialectOption.AnsiSql
                || scriptDialect != ScriptDialectOption.UseCurrentlySelectedProvider
                    && GetProviderForOption(scriptDialect) != connection.ProviderType);
        IsAccessProvider = connection?.ProviderType == DatabaseProviderType.MicrosoftAccess;
        RequiresObjectSchema = connection is not null
            && DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType)
            && (!string.Equals(SelectedObjectKind, "Trigger", StringComparison.OrdinalIgnoreCase)
                || connection.ProviderType != DatabaseProviderType.SqlServer);

        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            ViewModel = new ScriptBrowserViewModel();
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.ScriptBrowser))
        {
            ViewModel = new ScriptBrowserViewModel();
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} script browsing is not available in this release yet.";
            return;
        }

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (RequiresObjectSchema)
        {
            SelectedSchemaScope ??= connection.SelectedSchemaScope;
        }
        else
        {
            SelectedSchemaScope = null;
        }

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            ViewModel = new ScriptBrowserViewModel();
            StatusMessage = "Select a database to continue.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedObjectKind) || string.IsNullOrWhiteSpace(SelectedObjectName))
        {
            ViewModel = new ScriptBrowserViewModel();
            StatusMessage = "Select an object to view its script.";
            return;
        }

        if (RequiresObjectSchema && string.IsNullOrWhiteSpace(SelectedObjectSchemaName))
        {
            ViewModel = new ScriptBrowserViewModel();
            StatusMessage = "Select an object that includes a schema/owner.";
            return;
        }

        try
        {
            var useSummary = SupportsSummary
                && !string.Equals(ViewMode, "Definition", StringComparison.OrdinalIgnoreCase);
            var discovery = useSummary
                ? await _schemaDiscoveryService.DiscoverAccessObjectSummaryAsync(
                    connection,
                    SelectedDatabaseName,
                    SelectedObjectKind,
                    SelectedObjectName,
                    cancellationToken)
                : await _schemaDiscoveryService.DiscoverScriptBrowserAsync(
                    connection,
                    SelectedDatabaseName,
                    SelectedObjectKind,
                    SelectedObjectSchemaName ?? string.Empty,
                    SelectedObjectName,
                    scriptDialect,
                    cancellationToken);

            ViewModel = discovery;
            StatusMessage = discovery.ScriptStatusMessage;

            HttpContext.Session.SetObjectSelection(SelectedDatabaseName, SelectedObjectKind, SelectedObjectSchemaName, SelectedObjectName);
        }
        catch (DatabaseMetadataProviderException ex)
        {
            ViewModel = new ScriptBrowserViewModel();
            StatusMessage = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            ViewModel = new ScriptBrowserViewModel();
            StatusMessage = ex.Message;
        }
    }

    private static string GetScriptTargetDisplayName(ScriptDialectOption option, DatabaseProviderType? connectedProviderType)
    {
        if (option == ScriptDialectOption.AnsiSql)
        {
            return "ANSI SQL (SQL-92 subset)";
        }

        var providerType = GetProviderForOption(option) ?? connectedProviderType;
        return providerType is null
            ? "Use currently selected provider"
            : DatabaseProviderCapabilities.GetDisplayName(providerType.Value);
    }

    private static DatabaseProviderType? GetProviderForOption(ScriptDialectOption option)
    {
        return option switch
        {
            ScriptDialectOption.SqlServer => DatabaseProviderType.SqlServer,
            ScriptDialectOption.PostgreSql => DatabaseProviderType.PostgreSql,
            ScriptDialectOption.Oracle => DatabaseProviderType.Oracle,
            ScriptDialectOption.MySql => DatabaseProviderType.MySql,
            ScriptDialectOption.Sqlite => DatabaseProviderType.Sqlite,
            ScriptDialectOption.IBMDb2 => DatabaseProviderType.IBMDb2,
            ScriptDialectOption.MicrosoftAccess => DatabaseProviderType.MicrosoftAccess,
            _ => null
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
