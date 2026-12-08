using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Reporting;
using DatabaseProfiler.App.Services.Theme;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Json;

namespace DatabaseProfiler.App.Pages.ERD;

public class IndexModel : PageModel
{
    private const string AnonymousSettingsScopeCookie = "DatabaseProfiler.AnonymousSettingsScope";

    private static readonly JsonSerializerOptions DiagramJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SchemaDiscoveryService _schemaDiscoveryService;
    private readonly ErdGenerationService _erdGenerationService;
    private readonly ErdDiagramGraphBuilder _erdDiagramGraphBuilder;
    private readonly IErdLayoutStore _erdLayoutStore;
    private readonly ExportRobustnessOptions _exportOptions;

    public IndexModel(
        SchemaDiscoveryService schemaDiscoveryService,
        ErdGenerationService erdGenerationService,
        ErdDiagramGraphBuilder erdDiagramGraphBuilder,
        IErdLayoutStore erdLayoutStore,
        IOptions<ExportRobustnessOptions> exportOptions)
    {
        _schemaDiscoveryService = schemaDiscoveryService ?? throw new ArgumentNullException(nameof(schemaDiscoveryService));
        _erdGenerationService = erdGenerationService ?? throw new ArgumentNullException(nameof(erdGenerationService));
        _erdDiagramGraphBuilder = erdDiagramGraphBuilder ?? throw new ArgumentNullException(nameof(erdDiagramGraphBuilder));
        _erdLayoutStore = erdLayoutStore ?? throw new ArgumentNullException(nameof(erdLayoutStore));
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

    [BindProperty]
    public string LayoutStateJson { get; set; } = string.Empty;

    [BindProperty]
    public string SchemaScopeKey { get; set; } = string.Empty;

    public IReadOnlyList<SchemaTableModel> AvailableTables { get; private set; } = [];

    public string? DatabaseName { get; private set; }

    public string? ServerName { get; private set; }

    public string? StatusMessage { get; private set; }

    public string DiagramPayloadJson { get; private set; } = "null";

    public string SavedLayoutStateJson { get; private set; } = "null";

    public int AvailableRelationshipCount { get; private set; }

    public int AvailableExplicitRelationshipCount { get; private set; }

    public int AvailableSuggestedRelationshipCount { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostApplyTableSelectionAsync(CancellationToken cancellationToken)
    {
        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            StatusMessage = "Select a database before applying table selection.";
            return Page();
        }

        HttpContext.Session.SetSelectedTableValues(SelectedDatabaseName, SelectedTableIds);
        await LoadPageModelAsync(cancellationToken);

        if (SelectedTableIds.Count == 0)
        {
            StatusMessage = "Select at least one table before applying table selection.";
        }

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

    public IActionResult OnPostSaveLayout()
    {
        var connection = HttpContext.Session.GetConnection();
        var databaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (connection is null || string.IsNullOrWhiteSpace(databaseName))
        {
            return new JsonResult(new { success = false, message = "Select a database before saving layout." });
        }

        if (string.IsNullOrWhiteSpace(LayoutStateJson))
        {
            return new JsonResult(new { success = false, message = "No layout state was supplied." });
        }

        ErdLayoutState? layoutState;
        try
        {
            layoutState = JsonSerializer.Deserialize<ErdLayoutState>(LayoutStateJson, DiagramJsonOptions);
        }
        catch (JsonException)
        {
            return new JsonResult(new { success = false, message = "Layout payload is invalid." });
        }

        if (layoutState is null)
        {
            return new JsonResult(new { success = false, message = "Layout payload is invalid." });
        }

        var schemaScopeKey = !string.IsNullOrWhiteSpace(layoutState.SchemaScopeKey)
            ? layoutState.SchemaScopeKey
            : (string.IsNullOrWhiteSpace(SchemaScopeKey) ? "all" : SchemaScopeKey);

        _erdLayoutStore.Save(
            GetOrCreateUserScopeId(),
            connection.ProviderType.ToString(),
            databaseName,
            schemaScopeKey,
            layoutState);

        return new JsonResult(new { success = true, message = "Layout saved." });
    }

    public IActionResult OnPostResetSavedLayout()
    {
        var connection = HttpContext.Session.GetConnection();
        var databaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (connection is null || string.IsNullOrWhiteSpace(databaseName))
        {
            return new JsonResult(new { success = false, message = "Select a database before resetting layout." });
        }

        var scopeKey = string.IsNullOrWhiteSpace(SchemaScopeKey) ? "all" : SchemaScopeKey;
        var removed = _erdLayoutStore.Delete(
            GetOrCreateUserScopeId(),
            connection.ProviderType.ToString(),
            databaseName,
            scopeKey);

        return new JsonResult(new
        {
            success = true,
            message = removed ? "Saved layout reset." : "No saved layout was found for this scope."
        });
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
            SetEmptyDiagramPayload();
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Erd))
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} ERD generation is not available in this release yet.";
            AvailableTables = [];
            SetEmptyDiagramPayload();
            return;
        }

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (SelectedTableIds.Count == 0)
        {
            SelectedTableIds = HttpContext.Session
                .GetSelectedTableValues(SelectedDatabaseName)
                .ToList();
        }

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
            SetEmptyDiagramPayload();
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

            await BuildDiagramPayloadAsync(connection, cancellationToken);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading tables: {ex.Message}";
            AvailableTables = [];
            SetEmptyDiagramPayload();
        }
    }

    private async Task BuildDiagramPayloadAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            SetEmptyDiagramPayload();
            return;
        }

        var discoveredRelationships = await _schemaDiscoveryService.DiscoverRelationshipsAsync(
            connection,
            SelectedDatabaseName,
            cancellationToken);

        var columnsByTable = new Dictionary<string, IReadOnlyList<SchemaColumnModel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in AvailableTables)
        {
            var nodeKey = string.IsNullOrWhiteSpace(table.SchemaName)
                ? table.Name
                : $"{table.SchemaName}|{table.Name}";

            var columnBrowser = await _schemaDiscoveryService.DiscoverColumnBrowserAsync(
                connection,
                SelectedDatabaseName,
                AvailableTables,
                table.SchemaName,
                table.Name,
                cancellationToken);
            columnsByTable[nodeKey] = columnBrowser.Columns;
        }

        var graph = _erdDiagramGraphBuilder.BuildGraph(
            connection.ProviderType,
            SelectedDatabaseName,
            AvailableTables,
            discoveredRelationships.Relationships,
            SelectedSchemas,
            HttpContext.Session.GetTheme().ToString().ToLowerInvariant(),
            DateTimeOffset.UtcNow,
            columnsByTable);

        var userScopeId = GetOrCreateUserScopeId();
        var savedLayout = _erdLayoutStore.Load(
            userScopeId,
            connection.ProviderType.ToString(),
            SelectedDatabaseName,
            graph.SchemaScopeKey);

        if (savedLayout is not null)
        {
            var nodeLayoutByKey = savedLayout.Nodes
                .ToDictionary(item => item.NodeKey, item => item, StringComparer.OrdinalIgnoreCase);

            var mergedNodes = graph.Nodes
                .Select(node => nodeLayoutByKey.TryGetValue(node.NodeKey, out var savedNode)
                    ? node with
                    {
                        X = savedNode.X,
                        Y = savedNode.Y,
                        IsLocked = savedNode.IsLocked
                    }
                    : node)
                .ToArray();

            graph = graph with
            {
                Nodes = mergedNodes,
                Annotations = savedLayout.Annotations,
                Metadata = graph.Metadata with
                {
                    LayoutMode = savedLayout.LayoutMode,
                    SpacingMode = savedLayout.SpacingMode
                }
            };

            SavedLayoutStateJson = JsonSerializer.Serialize(savedLayout, DiagramJsonOptions);
        }
        else
        {
            SavedLayoutStateJson = "null";
        }

        AvailableRelationshipCount = graph.Edges.Count;
        AvailableExplicitRelationshipCount = graph.Edges.Count(item => item.RelationshipType == "explicit");
        AvailableSuggestedRelationshipCount = graph.Edges.Count(item => item.RelationshipType == "suggested");

        DiagramPayloadJson = JsonSerializer.Serialize(graph, DiagramJsonOptions);
    }

    private void SetEmptyDiagramPayload()
    {
        AvailableRelationshipCount = 0;
        AvailableExplicitRelationshipCount = 0;
        AvailableSuggestedRelationshipCount = 0;

        SavedLayoutStateJson = "null";

        var graph = _erdDiagramGraphBuilder.BuildEmptyGraph(
            SelectedDatabaseName ?? string.Empty,
            SelectedSchemas,
            HttpContext.Session.GetTheme().ToString().ToLowerInvariant(),
            DateTimeOffset.UtcNow);

        DiagramPayloadJson = JsonSerializer.Serialize(graph, DiagramJsonOptions);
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
