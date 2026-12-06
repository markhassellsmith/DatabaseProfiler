using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Npgsql;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class PostgreSqlMetadataProvider : IDatabaseMetadataProvider
{
    public DatabaseProviderType ProviderType => DatabaseProviderType.PostgreSql;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            await using var sqlConnection = new NpgsqlConnection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);
        }
        catch (NpgsqlException ex)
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
            await using var sqlConnection = new NpgsqlConnection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);

            await using var command = sqlConnection.CreateCommand();
            command.CommandText = """
                SELECT datname
                FROM pg_database
                WHERE datallowconn = TRUE
                  AND datistemplate = FALSE
                ORDER BY datname;
                """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                databaseNames.Add(reader.GetString(0));
            }
        }
        catch (NpgsqlException ex)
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
            return await PostgreSqlTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
        }
        catch (NpgsqlException ex)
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
            return await PostgreSqlTableAndColumnDiscovery.LoadColumnsAsync(connection, databaseName, schemaName, tableName, cancellationToken);
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseMetadataProviderException("Column discovery failed.", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);

        try
        {
            await using var sqlConnection = new NpgsqlConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            var views = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT table_schema, table_name
                FROM information_schema.views
                WHERE table_schema NOT IN ('information_schema', 'pg_catalog')
                ORDER BY table_schema, table_name;
                """, cancellationToken);

            var functions = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT DISTINCT ns.nspname AS routine_schema, p.proname AS routine_name
                FROM pg_proc p
                INNER JOIN pg_namespace ns ON ns.oid = p.pronamespace
                WHERE p.prokind IN ('f', 'a', 'w')
                  AND ns.nspname NOT IN ('information_schema', 'pg_catalog')
                  AND ns.nspname NOT LIKE 'pg_toast%'
                ORDER BY ns.nspname, p.proname;
                """, cancellationToken);

            var procedures = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT DISTINCT ns.nspname AS routine_schema, p.proname AS routine_name
                FROM pg_proc p
                INNER JOIN pg_namespace ns ON ns.oid = p.pronamespace
                WHERE p.prokind = 'p'
                  AND ns.nspname NOT IN ('information_schema', 'pg_catalog')
                  AND ns.nspname NOT LIKE 'pg_toast%'
                ORDER BY ns.nspname, p.proname;
                """, cancellationToken);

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
                UserDefinedTypes = []
            };
        }
        catch (NpgsqlException ex)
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
            await using var sqlConnection = new NpgsqlConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            if (objectKind.Equals("View", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadViewScriptAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            }

            if (objectKind.Equals("Function", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadRoutineScriptAsync(sqlConnection, objectSchemaName, objectName, "f", cancellationToken);
            }

            if (objectKind.Equals("StoredProcedure", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadRoutineScriptAsync(sqlConnection, objectSchemaName, objectName, "p", cancellationToken);
            }

            return null;
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseMetadataProviderException("Script discovery failed.", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await PostgreSqlRelationshipDiscovery.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseMetadataProviderException("Relationship discovery failed.", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await PostgreSqlConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseMetadataProviderException("Constraint discovery failed.", ex);
        }
    }

    private static async Task<string?> LoadViewScriptAsync(
        NpgsqlConnection sqlConnection,
        string schemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT pg_get_viewdef(cls.oid, TRUE)
            FROM pg_class cls
            INNER JOIN pg_namespace ns ON ns.oid = cls.relnamespace
            WHERE cls.relkind = 'v'
              AND ns.nspname = @SchemaName
              AND cls.relname = @ObjectName;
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
        NpgsqlConnection sqlConnection,
        string schemaName,
        string objectName,
        string routineKind,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT pg_get_functiondef(p.oid)
            FROM pg_proc p
            INNER JOIN pg_namespace ns ON ns.oid = p.pronamespace
            WHERE ns.nspname = @SchemaName
              AND p.proname = @ObjectName
              AND p.prokind = @RoutineKind
            ORDER BY pg_get_function_identity_arguments(p.oid)
            LIMIT 1;
            """;

        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@ObjectName", objectName);
        command.Parameters.AddWithValue("@RoutineKind", routineKind);

        var routineDefinition = await command.ExecuteScalarAsync(cancellationToken) as string;
        return string.IsNullOrWhiteSpace(routineDefinition)
            ? null
            : routineDefinition;
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"")}\"";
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
            throw new InvalidOperationException("PostgreSQL currently supports user name/password authentication only.");
        }

        if (string.IsNullOrWhiteSpace(connection.UserName) || string.IsNullOrWhiteSpace(connection.Password))
        {
            throw new InvalidOperationException("A user name and password are required for PostgreSQL connections.");
        }

        var (host, port) = ParseServerEndpoint(connection.ServerName);

        var builder = new NpgsqlConnectionStringBuilder
        {
            ApplicationName = "DatabaseProfiler.App",
            Host = host,
            Database = string.IsNullOrWhiteSpace(databaseName) ? "postgres" : databaseName,
            Username = connection.UserName,
            Password = connection.Password,
            SslMode = SslMode.Prefer
        };

        if (port.HasValue)
        {
            builder.Port = port.Value;
        }

        return builder.ConnectionString;
    }

    private static (string Host, int? Port) ParseServerEndpoint(string serverName)
    {
        var trimmedServerName = serverName.Trim();

        if (trimmedServerName.StartsWith("[", StringComparison.Ordinal) && trimmedServerName.Contains("]:", StringComparison.Ordinal))
        {
            var closingBracketIndex = trimmedServerName.IndexOf(']');
            var host = trimmedServerName.Substring(1, closingBracketIndex - 1);
            var portText = trimmedServerName.Substring(closingBracketIndex + 2);

            if (int.TryParse(portText, out var ipv6Port) && ipv6Port > 0)
            {
                return (host, ipv6Port);
            }
        }

        var colonParts = trimmedServerName.Split(':', StringSplitOptions.TrimEntries);
        if (colonParts.Length == 2 && int.TryParse(colonParts[1], out var port) && port > 0)
        {
            return (colonParts[0], port);
        }

        return (trimmedServerName, null);
    }

    private static async Task<IReadOnlyList<SchemaObjectEntryModel>> LoadObjectEntriesAsync(
        NpgsqlConnection sqlConnection,
        string commandText,
        CancellationToken cancellationToken)
    {
        var items = new List<SchemaObjectEntryModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = commandText;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new SchemaObjectEntryModel
            {
                SchemaName = reader.GetString(0),
                Name = reader.GetString(1)
            });
        }

        return items;
    }
}
