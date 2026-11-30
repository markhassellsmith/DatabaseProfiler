using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;

namespace DatabaseProfiler.App.Services.Discovery;

public sealed class SchemaDiscoveryService
{
    private readonly IDatabaseMetadataProviderResolver _providerResolver;

    public SchemaDiscoveryService(IDatabaseMetadataProviderResolver providerResolver)
    {
        _providerResolver = providerResolver;
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverTablesAsync(connection, databaseName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverColumnBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string? selectedTableSchemaName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);
        return await DiscoverColumnBrowserAsync(connection, databaseName, tables, selectedTableSchemaName, selectedTableName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverColumnBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<SchemaTableModel> tables,
        string? selectedTableSchemaName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        ArgumentNullException.ThrowIfNull(tables);

        var selectedTable = ResolveSelectedTable(tables, selectedTableSchemaName, selectedTableName);

        var columns = selectedTable is null
            ? []
            : await _providerResolver.Resolve(connection).DiscoverColumnsAsync(connection, databaseName, selectedTable.SchemaName, selectedTable.Name, cancellationToken);

        return new SchemaBrowserViewModel
        {
            ColumnCount = columns.Count,
            Columns = columns,
            DatabaseName = databaseName,
            ServerName = connection.ServerName,
            SelectedTableSchemaName = selectedTable?.SchemaName,
            SelectedTableName = selectedTable?.Name,
            TableCount = tables.Count,
            Tables = tables
        };
    }

    public async Task<ScriptBrowserViewModel> DiscoverScriptBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectKind))
        {
            throw new InvalidOperationException("An object kind is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectSchemaName))
        {
            throw new InvalidOperationException("An object schema name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectName))
        {
            throw new InvalidOperationException("An object name is required before script discovery can run.");
        }

        var script = await DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, cancellationToken);
        var scriptLines = SplitScriptLines(script);

        return new ScriptBrowserViewModel
        {
            DatabaseName = databaseName,
            ObjectKindLabel = GetObjectKindLabel(objectKind),
            ObjectName = objectName,
            ObjectSchemaName = objectSchemaName,
            ScriptLines = scriptLines,
            ScriptStatusMessage = scriptLines.Count == 0 ? "No CREATE script was returned for this object." : null,
            ServerName = connection.ServerName
        };
    }

    public async Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectKind))
        {
            throw new InvalidOperationException("An object kind is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectSchemaName))
        {
            throw new InvalidOperationException("An object schema name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectName))
        {
            throw new InvalidOperationException("An object name is required before script discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var objectBrowser = await DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
        var columnBrowser = await DiscoverColumnBrowserAsync(connection, databaseName, objectBrowser.Tables, null, selectedTableName, cancellationToken);

        return new SchemaBrowserViewModel
        {
            ColumnCount = columnBrowser.ColumnCount,
            Columns = columnBrowser.Columns,
            DatabaseName = databaseName,
            ServerName = connection.ServerName,
            FunctionCount = objectBrowser.FunctionCount,
            Functions = objectBrowser.Functions,
            SelectedTableName = columnBrowser.SelectedTableName,
            StoredProcedureCount = objectBrowser.StoredProcedureCount,
            StoredProcedures = objectBrowser.StoredProcedures,
            TableCount = objectBrowser.TableCount,
            Tables = objectBrowser.Tables,
            ViewCount = objectBrowser.ViewCount,
            Views = objectBrowser.Views
        };
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
    }

    private static SchemaTableModel? ResolveSelectedTable(
        IReadOnlyList<SchemaTableModel> tables,
        string? selectedTableSchemaName,
        string? selectedTableName)
    {
        if (!string.IsNullOrWhiteSpace(selectedTableSchemaName) && !string.IsNullOrWhiteSpace(selectedTableName))
        {
            var exactMatch = tables.FirstOrDefault(table =>
                string.Equals(table.SchemaName, selectedTableSchemaName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase));

            if (exactMatch is not null)
            {
                return exactMatch;
            }
        }

        if (!string.IsNullOrWhiteSpace(selectedTableName))
        {
            var nameMatch = tables.FirstOrDefault(table => string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase));
            if (nameMatch is not null)
            {
                return nameMatch;
            }
        }

        return tables.FirstOrDefault();
    }

    private static string GetObjectKindLabel(string objectKind)
    {
        return objectKind.Trim().ToLowerInvariant() switch
        {
            "view" => "View",
            "function" => "Function",
            "storedprocedure" => "Stored Procedure",
            "userdefinedtype" => "User-Defined Type",
            _ => objectKind
        };
    }

    private static IReadOnlyList<ScriptLineModel> SplitScriptLines(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return [];
        }

        var normalizedScript = script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalizedScript.Split('\n');
        var items = new List<ScriptLineModel>(lines.Length);

        for (var i = 0; i < lines.Length; i++)
        {
            items.Add(new ScriptLineModel
            {
                LineNumber = i + 1,
                Text = lines[i]
            });
        }

        return items;
    }
}
