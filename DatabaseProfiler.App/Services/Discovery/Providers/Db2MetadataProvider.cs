using System.Text;
using System.Data.Common;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using IBM.Data.Db2;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class Db2MetadataProvider : IDatabaseMetadataProvider
{
    private const int DefaultPort = 25000;
    private const string DefaultDatabaseName = "SAMPLE";
    private static readonly object NativePathSync = new();
    private static bool NativePathConfigured;

    public DatabaseProviderType ProviderType => DatabaseProviderType.IBMDb2;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            await using var sqlConnection = new DB2Connection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException($"Connection validation failed: {ex.Message}", ex);
        }
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            await using var sqlConnection = new DB2Connection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);

            await using var command = sqlConnection.CreateCommand();
            command.CommandText = "SELECT CURRENT SERVER FROM SYSIBM.SYSDUMMY1";

            var currentServer = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
            if (string.IsNullOrWhiteSpace(currentServer))
            {
                return [DefaultDatabaseName];
            }

            return [currentServer.Trim()];
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException($"Database discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await Db2TableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
        }
        catch (DB2Exception ex)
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
            return await Db2TableAndColumnDiscovery.LoadColumnsAsync(connection, databaseName, schemaName, tableName, cancellationToken);
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException($"Column discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);

        try
        {
            await using var sqlConnection = new DB2Connection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            var views = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT viewschema, viewname
                FROM syscat.views
                WHERE viewschema NOT LIKE 'SYS%'
                ORDER BY viewschema, viewname
                """, cancellationToken);

            var functions = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT routineschema, routinename,
                       CASE WHEN text IS NOT NULL
                                 AND LANGUAGE <> 'JAVA'
                                 AND UPPER(routinename) NOT LIKE '%JAR%' THEN 1 ELSE 0 END AS script_available
                FROM syscat.routines
                WHERE routinetype = 'F'
                  AND routineschema NOT LIKE 'SYS%'
                ORDER BY routineschema, routinename
                """, cancellationToken);

            var procedures = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT routineschema, routinename,
                       CASE WHEN text IS NOT NULL
                                 AND LANGUAGE <> 'JAVA'
                                 AND UPPER(routinename) NOT LIKE '%JAR%' THEN 1 ELSE 0 END AS script_available
                FROM syscat.routines
                WHERE routinetype = 'P'
                  AND routineschema NOT LIKE 'SYS%'
                ORDER BY routineschema, routinename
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
        catch (DB2Exception ex)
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
            await using var sqlConnection = new DB2Connection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            if (objectKind.Equals("View", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadViewScriptAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            }

            if (objectKind.Equals("Function", StringComparison.OrdinalIgnoreCase)
                || objectKind.Equals("StoredProcedure", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadRoutineScriptAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            }

            if (objectKind.Equals("Trigger", StringComparison.OrdinalIgnoreCase))
            {
                return await LoadTriggerScriptAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            }

            return null;
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException("Script discovery failed.", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await Db2RelationshipDiscovery.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException($"Relationship discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await Db2ConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException($"Constraint discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = new DB2Connection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);
            return await LoadTriggersAsync(sqlConnection, cancellationToken);
        }
        catch (DB2Exception ex)
        {
            throw new DatabaseMetadataProviderException($"Trigger discovery failed: {ex.Message}", ex);
        }
    }

    private static async Task<string?> LoadViewScriptAsync(
        DB2Connection sqlConnection,
        string schemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT text
            FROM syscat.views
            WHERE viewschema = ?
              AND viewname = ?
            """;
        command.Parameters.Add(new DB2Parameter { Value = schemaName.ToUpperInvariant() });
        command.Parameters.Add(new DB2Parameter { Value = objectName.ToUpperInvariant() });

        var viewDefinition = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
        if (string.IsNullOrWhiteSpace(viewDefinition))
        {
            return null;
        }

        return $"CREATE OR REPLACE VIEW {QuoteIdentifier(schemaName)}.{QuoteIdentifier(objectName)} AS\n{viewDefinition.Trim()};";
    }

    private static async Task<string?> LoadRoutineScriptAsync(
        DB2Connection sqlConnection,
        string schemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT text
            FROM syscat.routines
            WHERE routineschema = ?
              AND routinename = ?
            FETCH FIRST 1 ROW ONLY
            """;
        command.Parameters.Add(new DB2Parameter { Value = schemaName.ToUpperInvariant() });
        command.Parameters.Add(new DB2Parameter { Value = objectName.ToUpperInvariant() });

        var routineDefinition = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
        return string.IsNullOrWhiteSpace(routineDefinition)
            ? null
            : routineDefinition.Trim();
    }

    private static async Task<IReadOnlyList<SchemaTriggerModel>> LoadTriggersAsync(
        DB2Connection sqlConnection,
        CancellationToken cancellationToken)
    {
        var triggers = new List<SchemaTriggerModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT trigschema,
                   trigname,
                   tabname,
                   event,
                   granularity,
                   text
            FROM syscat.triggers
            WHERE trigschema NOT LIKE 'SYS%'
            ORDER BY trigschema, tabname, trigname
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var schemaName = (Convert.ToString(reader.GetValue(0)) ?? string.Empty).TrimEnd();
            var triggerName = (Convert.ToString(reader.GetValue(1)) ?? string.Empty).TrimEnd();
            var tableName = reader.IsDBNull(2) ? null : (Convert.ToString(reader.GetValue(2)) ?? string.Empty).TrimEnd();
            var triggerEvent = reader.IsDBNull(3) ? null : (Convert.ToString(reader.GetValue(3)) ?? string.Empty).TrimEnd();
            var granularity = reader.IsDBNull(4) ? null : (Convert.ToString(reader.GetValue(4)) ?? string.Empty).TrimEnd();
            var definition = reader.IsDBNull(5) ? null : Convert.ToString(reader.GetValue(5));

            triggers.Add(new SchemaTriggerModel
            {
                SchemaName = schemaName,
                Name = triggerName,
                TableName = tableName,
                TriggerEvent = triggerEvent,
                TriggerLevel = granularity,
                IsEnabled = true,
                Definition = definition,
                TriggerScope = "Object"
            });
        }

        return triggers;
    }

    private static async Task<string?> LoadTriggerScriptAsync(
        DB2Connection sqlConnection,
        string schemaName,
        string triggerName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT text
            FROM syscat.triggers
            WHERE trigschema = ?
              AND trigname = ?
            FETCH FIRST 1 ROW ONLY
            """;
        command.Parameters.Add(new DB2Parameter { Value = schemaName.ToUpperInvariant() });
        command.Parameters.Add(new DB2Parameter { Value = triggerName.ToUpperInvariant() });

        var triggerDefinition = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
        if (string.IsNullOrWhiteSpace(triggerDefinition))
        {
            return null;
        }

        return triggerDefinition.Trim();
    }

    private static async Task<IReadOnlyList<SchemaObjectEntryModel>> LoadObjectEntriesAsync(
        DB2Connection sqlConnection,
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
                SchemaName = (Convert.ToString(reader.GetValue(0)) ?? string.Empty).TrimEnd(),
                Name = (Convert.ToString(reader.GetValue(1)) ?? string.Empty).TrimEnd(),
                ScriptAvailable = reader.FieldCount < 3 || ReadBoolean(reader, 2)
            });
        }

        return entries;
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"")}\"";
    }

    private static bool ReadBoolean(DbDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return false;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            bool boolValue => boolValue,
            int intValue => intValue != 0,
            long longValue => longValue != 0,
            short shortValue => shortValue != 0,
            byte byteValue => byteValue != 0,
            decimal decimalValue => decimalValue != 0,
            _ => Convert.ToBoolean(value)
        };
    }

    internal static string BuildConnectionString(ConnectionSessionModel connection, string? databaseName = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        EnsureNativePathConfigured();

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before connecting.");
        }

        if (connection.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough)
        {
            throw new InvalidOperationException("IBM Db2 currently supports user name/password authentication only.");
        }

        if (string.IsNullOrWhiteSpace(connection.UserName) || string.IsNullOrWhiteSpace(connection.Password))
        {
            throw new InvalidOperationException("A user name and password are required for IBM Db2 connections.");
        }

        var (host, port) = ParseServerEndpoint(connection.ServerName);
        var resolvedDatabase = string.IsNullOrWhiteSpace(databaseName) ? DefaultDatabaseName : databaseName;

        var builder = new StringBuilder();
        builder.Append("Server=");
        builder.Append(EscapeConnectionValue(host));
        builder.Append(':');
        builder.Append(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.Append(';');
        builder.Append("Database=");
        builder.Append(EscapeConnectionValue(resolvedDatabase));
        builder.Append(';');
        builder.Append("UID=");
        builder.Append(EscapeConnectionValue(connection.UserName));
        builder.Append(';');
        builder.Append("PWD=");
        builder.Append(EscapeConnectionValue(connection.Password));
        builder.Append(';');

        return builder.ToString();
    }

    private static string EscapeConnectionValue(string value)
    {
        return value.Replace(";", ";;", StringComparison.Ordinal);
    }

    private static void EnsureNativePathConfigured()
    {
        if (NativePathConfigured)
        {
            return;
        }

        lock (NativePathSync)
        {
            if (NativePathConfigured)
            {
                return;
            }

            var baseDirectory = AppContext.BaseDirectory;
            var candidateDirectories = new[]
            {
                Path.Combine(baseDirectory, "clidriver", "bin"),
                Path.Combine(baseDirectory, "clidriver", "bin", "icc64")
            };

            var existingDirectories = candidateDirectories
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (existingDirectories.Length > 0)
            {
                var currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                var pathSegments = currentPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                    .Select(segment => segment.Trim())
                    .Where(segment => segment.Length > 0)
                    .ToList();

                foreach (var directory in existingDirectories)
                {
                    if (!pathSegments.Contains(directory, StringComparer.OrdinalIgnoreCase))
                    {
                        pathSegments.Insert(0, directory);
                    }
                }

                var updatedPath = string.Join(Path.PathSeparator, pathSegments);
                Environment.SetEnvironmentVariable("PATH", updatedPath);
            }

            NativePathConfigured = true;
        }
    }

    private static (string Host, int Port) ParseServerEndpoint(string serverName)
    {
        var trimmed = serverName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new InvalidOperationException("A server name is required before connecting.");
        }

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
                return (host, DefaultPort);
            }

            if (!remainder.StartsWith(':'))
            {
                throw new InvalidOperationException("Use host:port format when specifying an IBM Db2 port.");
            }

            var portText = remainder[1..].Trim();
            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid IBM Db2 port number is required when using host:port format.");
            }

            return (host, port);
        }

        var colonSeparatorIndex = trimmed.LastIndexOf(':');
        if (colonSeparatorIndex > 0 && colonSeparatorIndex < trimmed.Length - 1 && trimmed.Count(character => character == ':') == 1)
        {
            var host = trimmed[..colonSeparatorIndex].Trim();
            var portText = trimmed[(colonSeparatorIndex + 1)..].Trim();

            if (string.IsNullOrWhiteSpace(host))
            {
                throw new InvalidOperationException("A host name is required before connecting.");
            }

            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid IBM Db2 port number is required when using host:port format.");
            }

            return (host, port);
        }

        var commaSeparatorIndex = trimmed.LastIndexOf(',');
        if (commaSeparatorIndex > 0 && commaSeparatorIndex < trimmed.Length - 1 && trimmed.Count(character => character == ',') == 1)
        {
            var host = trimmed[..commaSeparatorIndex].Trim();
            var portText = trimmed[(commaSeparatorIndex + 1)..].Trim();

            if (string.IsNullOrWhiteSpace(host))
            {
                throw new InvalidOperationException("A host name is required before connecting.");
            }

            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid IBM Db2 port number is required when using host,port format.");
            }

            return (host, port);
        }

        return (trimmed, DefaultPort);
    }
}
