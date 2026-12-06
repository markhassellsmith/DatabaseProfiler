using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.AspNetCore.Mvc;

namespace DatabaseProfiler.App.ViewComponents;

public class ContextBreadcrumbViewComponent : ViewComponent
{
    public IViewComponentResult Invoke()
    {
        var connection = HttpContext.Session.GetConnection();
        var currentPath = HttpContext.Request.Path.Value ?? string.Empty;
        var showObjectForPath = currentPath.StartsWith("/ColumnBrowser", StringComparison.OrdinalIgnoreCase)
            || currentPath.StartsWith("/Profiling", StringComparison.OrdinalIgnoreCase)
            || currentPath.StartsWith("/ScriptBrowser", StringComparison.OrdinalIgnoreCase);

        var providerType = connection?.ProviderType ?? DatabaseProviderType.SqlServer;
        var supportsSchemas = DatabaseProviderCapabilities.SupportsObjectSchemas(providerType);

        var model = new ContextBreadcrumbViewModel
        {
            ProviderName = DatabaseProviderCapabilities.GetDisplayName(providerType),
            ServerName = providerType == DatabaseProviderType.MicrosoftAccess
                ? FormatAccessSourceName(connection?.ServerName)
                : connection?.ServerName,
            ServerLabel = providerType == DatabaseProviderType.MicrosoftAccess ? "File" : "Server",
            DatabaseName = connection?.SelectedDatabaseName,
            SupportsSchemaScopes = supportsSchemas,
            SchemaName = supportsSchemas ? connection?.SelectedSchemaScope : null,
            ObjectKind = showObjectForPath ? connection?.SelectedObjectKind : null,
            ObjectSchemaName = showObjectForPath ? connection?.SelectedObjectSchemaName : null,
            ObjectName = showObjectForPath ? connection?.SelectedObjectName : null
        };

        return View(model);
    }

    private static string? FormatAccessSourceName(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return sourcePath;
        }

        var fileName = Path.GetFileName(sourcePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return sourcePath;
        }

        var separatorIndex = fileName.IndexOf('_');
        if (separatorIndex > 0)
        {
            var prefix = fileName[..separatorIndex];
            if (prefix.Length == 32 && prefix.All(Uri.IsHexDigit))
            {
                return fileName[(separatorIndex + 1)..];
            }
        }

        return fileName;
    }
}

public class ContextBreadcrumbViewModel
{
    public string? ProviderName { get; set; }
    public string? ServerName { get; set; }
    public string ServerLabel { get; set; } = "Server";
    public string? DatabaseName { get; set; }
    public bool SupportsSchemaScopes { get; set; }
    public string? SchemaName { get; set; }
    public string? ObjectKind { get; set; }
    public string? ObjectSchemaName { get; set; }
    public string? ObjectName { get; set; }

    public bool HasProvider => !string.IsNullOrWhiteSpace(ProviderName);
    public bool HasServer => !string.IsNullOrWhiteSpace(ServerName);
    public bool HasDatabase => !string.IsNullOrWhiteSpace(DatabaseName);
    public bool HasSchema => SupportsSchemaScopes && HasDatabase;
    public bool HasObject => !string.IsNullOrWhiteSpace(ObjectName);

    public string SchemaDisplayName => string.IsNullOrWhiteSpace(SchemaName) ? "All Schemas" : SchemaName;

    public string ObjectDisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ObjectName))
                return string.Empty;

            if (string.IsNullOrWhiteSpace(ObjectSchemaName))
                return ObjectName;

            if (HasSchema && string.Equals(SchemaName, ObjectSchemaName, StringComparison.OrdinalIgnoreCase))
                return ObjectName;

            return $"{ObjectSchemaName}.{ObjectName}";
        }
    }

    public string ObjectKindDisplay
    {
        get
        {
            return ObjectKind switch
            {
                "Table" => "Table",
                "View" => "View",
                "Function" => "Function",
                "StoredProcedure" => "Stored Procedure",
                "UserDefinedType" => "User-Defined Type",
                _ => "Object"
            };
        }
    }
}
