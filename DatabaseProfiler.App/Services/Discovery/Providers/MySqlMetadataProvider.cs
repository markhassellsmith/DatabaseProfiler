using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using MySqlConnector;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class MySqlMetadataProvider : IDatabaseMetadataProvider
{
    public DatabaseProviderType ProviderType => DatabaseProviderType.MySql;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            await using var sqlConnection = new MySqlConnection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Connection validation failed.", ex);
        }
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var databaseNames = new List<string>();

        try
        {
            await using var sqlConnection = new MySqlConnection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);

            await using var command = sqlConnection.CreateCommand();
            command.CommandText = """
                SELECT schema_name
                FROM information_schema.schemata
                WHERE schema_name NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')
                ORDER BY schema_name;
                """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                databaseNames.Add(reader.GetString(0));
            }
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Database discovery failed.", ex);
        }

        return databaseNames;
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await MySqlTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Table discovery failed.", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await MySqlTableAndColumnDiscovery.LoadColumnsAsync(connection, databaseName, schemaName, tableName, cancellationToken);
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Column discovery failed.", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);

        try
        {
            await using var sqlConnection = new MySqlConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            var views = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT table_schema, table_name
                FROM information_schema.views
                WHERE table_schema = DATABASE()
                ORDER BY table_schema, table_name;
                """, cancellationToken);

            var functions = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT routine_schema, routine_name
                FROM information_schema.routines
                WHERE routine_schema = DATABASE()
                  AND routine_type = 'FUNCTION'
                ORDER BY routine_schema, routine_name;
                """, cancellationToken);

            var procedures = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT routine_schema, routine_name
                FROM information_schema.routines
                WHERE routine_schema = DATABASE()
                  AND routine_type = 'PROCEDURE'
                ORDER BY routine_schema, routine_name;
                """, cancellationToken);

            var objectLevelTriggers = await LoadTriggersAsync(sqlConnection, cancellationToken);

            return new SchemaBrowserViewModel
            {
                ServerName = connection.ServerName,
                DatabaseName = databaseName,
                TableCount = tables.Count,
                Tables = tables,
                ViewCount = views.Count,
                Views = views,
                FunctionCount = functions.Count,
                Functions = functions,
                StoredProcedureCount = procedures.Count,
                StoredProcedures = procedures,
                UserDefinedTypeCount = 0,
                UserDefinedTypes = [],
                ObjectLevelTriggerCount = objectLevelTriggers.Count,
                ObjectLevelTriggers = objectLevelTriggers,
                DatabaseLevelTriggerCount = 0,
                DatabaseLevelTriggers = [],
                ServerLevelTriggerCount = 0,
                ServerLevelTriggers = []
            };
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Object discovery failed.", ex);
        }
    }

    public async Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = new MySqlConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            if (objectKind.Equals("View", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadViewScriptAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            }

            if (objectKind.Equals("Function", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadRoutineScriptAsync(sqlConnection, objectSchemaName, objectName, "FUNCTION", cancellationToken);
            }

            if (objectKind.Equals("StoredProcedure", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadRoutineScriptAsync(sqlConnection, objectSchemaName, objectName, "PROCEDURE", cancellationToken);
            }

            if (objectKind.Equals("Trigger", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadTriggerScriptAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            }

            return null;
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Script discovery failed.", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await MySqlRelationshipDiscovery.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Relationship discovery failed.", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await MySqlConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Constraint discovery failed.", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = new MySqlConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);
            return await LoadTriggersAsync(sqlConnection, cancellationToken);
        }
        catch (MySqlException ex)
        {
            throw new DatabaseMetadataProviderException("Trigger discovery failed.", ex);
        }
    }

    private static async Task<string?> LoadViewScriptAsync(
        MySqlConnection sqlConnection,
        string schemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT view_definition
            FROM information_schema.views
            WHERE table_schema = @SchemaName
              AND table_name = @ObjectName;
            """;
        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@ObjectName", objectName);

        var viewDefinition = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (string.IsNullOrWhiteSpace(viewDefinition))
        {
            return null;
        }

        return $"CREATE OR REPLACE VIEW {QuoteIdentifier(schemaName)}.{QuoteIdentifier(objectName)} AS\n{viewDefinition};";
    }

    private static async Task<string?> LoadRoutineScriptAsync(
        MySqlConnection sqlConnection,
        string schemaName,
        string objectName,
        string routineKind,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"SHOW CREATE {routineKind} {QuoteIdentifier(schemaName)}.{QuoteIdentifier(objectName)};";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        for (var index = 0; index < reader.FieldCount; index++)
        {
            var fieldName = reader.GetName(index);
            if (fieldName.StartsWith("Create ", StringComparison.OrdinalIgnoreCase) && !reader.IsDBNull(index))
            {
                return reader.GetString(index);
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<SchemaTriggerModel>> LoadTriggersAsync(
        MySqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var triggers = new List<SchemaTriggerModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT trigger_schema,
                   event_object_table,
                   trigger_name,
                   event_manipulation,
                   action_timing,
                   action_orientation
            FROM information_schema.triggers
            WHERE trigger_schema = DATABASE()
            ORDER BY trigger_schema, event_object_table, trigger_name;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            triggers.Add(new SchemaTriggerModel
            {
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Name = reader.GetString(2),
                TriggerEvent = reader.GetString(3),
                TriggerTiming = reader.GetString(4),
                TriggerLevel = reader.IsDBNull(5) ? null : reader.GetString(5),
                IsEnabled = true,
                TriggerScope = "Object"
            });
        }

        return triggers;
    }

    private static async Task<string?> LoadTriggerScriptAsync(
        MySqlConnection sqlConnection,
        string schemaName,
        string triggerName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"SHOW CREATE TRIGGER {QuoteIdentifier(schemaName)}.{QuoteIdentifier(triggerName)};";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        for (var index = 0; index < reader.FieldCount; index++)
        {
            var fieldName = reader.GetName(index);
            if ((fieldName.Equals("SQL Original Statement", StringComparison.OrdinalIgnoreCase)
                || fieldName.Equals("Create Trigger", StringComparison.OrdinalIgnoreCase))
                && !reader.IsDBNull(index))
            {
                return reader.GetString(index);
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<SchemaObjectEntryModel>> LoadObjectEntriesAsync(
        MySqlConnection sqlConnection,
        string query,
        CancellationToken cancellationToken)
    {
        var entries = new List<SchemaObjectEntryModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = query;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(new SchemaObjectEntryModel
            {
                SchemaName = reader.GetString(0),
                Name = reader.GetString(1)
            });
        }

        return entries;
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"`{identifier.Replace("`", "``")}`";
    }

    internal static string BuildConnectionString(ConnectionSessionModel connection, string? databaseName = null)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before connecting.");
        }

        if (connection.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough)
        {
            throw new InvalidOperationException("MySQL currently supports user name/password authentication only.");
        }

        if (string.IsNullOrWhiteSpace(connection.UserName) || string.IsNullOrWhiteSpace(connection.Password))
        {
            throw new InvalidOperationException("A user name and password are required for MySQL connections.");
        }

        var (host, port) = ParseServerEndpoint(connection.ServerName);

        var builder = new MySqlConnectionStringBuilder
        {
            ApplicationName = "DatabaseProfiler.App",
            Server = host,
            Port = (uint)port,
            Database = string.IsNullOrWhiteSpace(databaseName) ? "information_schema" : databaseName,
            UserID = connection.UserName,
            Password = connection.Password,
            SslMode = MySqlSslMode.Preferred,
            AllowPublicKeyRetrieval = true
        };

        return builder.ConnectionString;
    }

    private static (string Host, int Port) ParseServerEndpoint(string serverName)
    {
        var trimmed = serverName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new InvalidOperationException("A server name is required before connecting.");
        }

        const int defaultPort = 3306;

        if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.Contains(']'))
        {
            var closingBracket = trimmed.IndexOf(']');
            var host = trimmed[1..closingBracket].Trim();
            var remainder = closingBracket + 1 < trimmed.Length ? trimmed[(closingBracket + 1)..].Trim() : string.Empty;

            if (string.IsNullOrWhiteSpace(host))
            {
                throw new InvalidOperationException("A host name is required before connecting.");
            }

            if (string.IsNullOrWhiteSpace(remainder))
            {
                return (host, defaultPort);
            }

            if (!remainder.StartsWith(':'))
            {
                throw new InvalidOperationException("Use host:port format when specifying a MySQL port.");
            }

            var portText = remainder[1..].Trim();
            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid MySQL port number is required when using host:port format.");
            }

            return (host, port);
        }

        var separatorIndex = trimmed.LastIndexOf(':');
        if (separatorIndex > 0 && separatorIndex < trimmed.Length - 1 && trimmed.Count(character => character == ':') == 1)
        {
            var host = trimmed[..separatorIndex].Trim();
            var portText = trimmed[(separatorIndex + 1)..].Trim();

            if (string.IsNullOrWhiteSpace(host))
            {
                throw new InvalidOperationException("A host name is required before connecting.");
            }

            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid MySQL port number is required when using host:port format.");
            }

            return (host, port);
        }

        return (trimmed, defaultPort);
    }
}
