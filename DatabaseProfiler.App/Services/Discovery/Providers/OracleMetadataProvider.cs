using System.Data;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Oracle.ManagedDataAccess.Client;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class OracleMetadataProvider : IDatabaseMetadataProvider
{
    private const int DefaultPort = 1521;

    public DatabaseProviderType ProviderType => DatabaseProviderType.Oracle;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            await using var sqlConnection = new OracleConnection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Connection validation failed: {FormatOracleConnectionError(ex)}", ex);
        }
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            var endpoint = ParseServerEndpoint(connection.ServerName!);

            await using var sqlConnection = new OracleConnection(BuildConnectionString(connection));
            await sqlConnection.OpenAsync(cancellationToken);

            await using var command = sqlConnection.CreateCommand();
            command.CommandText = "SELECT SYS_CONTEXT('USERENV', 'CON_NAME') FROM dual";

            var connectedContainer = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
            if (!string.IsNullOrWhiteSpace(connectedContainer))
            {
                return [connectedContainer.Trim()];
            }

            return [endpoint.ServiceName];
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Database discovery failed: {FormatOracleConnectionError(ex)}", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await OracleTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Table discovery failed: {FormatOracleConnectionError(ex)}", ex);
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
            return await OracleTableAndColumnDiscovery.LoadColumnsAsync(connection, databaseName, schemaName, tableName, cancellationToken);
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Column discovery failed: {FormatOracleConnectionError(ex)}", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);

        try
        {
            await using var sqlConnection = new OracleConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            var views = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT owner, object_name
                FROM all_objects
                WHERE object_type = 'VIEW'
                  AND owner NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS')
                ORDER BY owner, object_name
                """, cancellationToken);

            var functions = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT owner, object_name
                FROM all_objects
                WHERE object_type = 'FUNCTION'
                  AND owner NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS')
                ORDER BY owner, object_name
                """, cancellationToken);

            var procedures = await LoadObjectEntriesAsync(sqlConnection, """
                SELECT owner, object_name
                FROM all_objects
                WHERE object_type = 'PROCEDURE'
                  AND owner NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS')
                ORDER BY owner, object_name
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
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Object discovery failed: {FormatOracleConnectionError(ex)}", ex);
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
            await using var sqlConnection = new OracleConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            var objectType = objectKind switch
            {
                var value when value.Equals("View", StringComparison.OrdinalIgnoreCase) => "VIEW",
                var value when value.Equals("Function", StringComparison.OrdinalIgnoreCase) => "FUNCTION",
                var value when value.Equals("StoredProcedure", StringComparison.OrdinalIgnoreCase) => "PROCEDURE",
                _ => null
            };

            if (string.IsNullOrWhiteSpace(objectType))
            {
                return null;
            }

            if (objectType == "VIEW")
            {
                var viewText = await LoadViewTextAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
                if (!string.IsNullOrWhiteSpace(viewText))
                {
                    return $"CREATE OR REPLACE VIEW {QuoteIdentifier(objectSchemaName)}.{QuoteIdentifier(objectName)} AS\n{viewText.Trim()};";
                }
            }

            try
            {
                return await LoadObjectScriptAsync(sqlConnection, objectType, objectSchemaName, objectName, cancellationToken);
            }
            catch (OracleException ex) when (ex.Number == 31603)
            {
                return null;
            }
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Script discovery failed: {FormatOracleConnectionError(ex)}", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await OracleRelationshipDiscovery.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Relationship discovery failed: {FormatOracleConnectionError(ex)}", ex);
        }
    }

    private static async Task<string?> LoadObjectScriptAsync(
        OracleConnection sqlConnection,
        string objectType,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.BindByName = true;
        command.CommandText = "SELECT DBMS_METADATA.GET_DDL(:ObjectType, :ObjectName, :SchemaName) FROM dual";
        command.Parameters.Add(new OracleParameter("ObjectType", OracleDbType.Varchar2, objectType, ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("ObjectName", OracleDbType.Varchar2, objectName, ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("SchemaName", OracleDbType.Varchar2, objectSchemaName, ParameterDirection.Input));

        var ddl = await command.ExecuteScalarAsync(cancellationToken);
        if (ddl is null || ddl is DBNull)
        {
            return null;
        }

        var script = Convert.ToString(ddl);
        return string.IsNullOrWhiteSpace(script) ? null : script.Trim();
    }

    private static async Task<string?> LoadViewTextAsync(
        OracleConnection sqlConnection,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.BindByName = true;
        command.CommandText = """
            SELECT text
            FROM all_views
            WHERE owner = :SchemaName
              AND view_name = :ObjectName
            """;
        command.Parameters.Add("SchemaName", OracleDbType.Varchar2).Value = objectSchemaName;
        command.Parameters.Add("ObjectName", OracleDbType.Varchar2).Value = objectName;

        var viewText = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
        return string.IsNullOrWhiteSpace(viewText) ? null : viewText;
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static async Task<IReadOnlyList<SchemaObjectEntryModel>> LoadObjectEntriesAsync(
        OracleConnection sqlConnection,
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

    private static string FormatOracleConnectionError(OracleException ex)
    {
        var baseMessage = $"ORA-{ex.Number:00000}: {ex.Message}";

        var providerErrorDetails = ex.Errors
            .Cast<OracleError>()
            .Select(error => $"ORA-{error.Number:00000}: {error.Message}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var normalizedNumber = ex.Number;
        if (ex.Number == 50000 && ex.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            normalizedNumber = 12170;
        }

        var hint = normalizedNumber switch
        {
            1017 => "Verify Oracle username/password credentials.",
            12154 => "Verify the service naming format and use host[:port]/service-name.",
            12514 => "Verify the service name exists on the listener (for example FREEPDB1).",
            12541 => "No listener response. Verify host, port, listener status, and NAT forwarding.",
            12170 => "Connection timed out. Verify network path, host/port, and firewall rules.",
            17002 => "I/O error. Verify host[:port]/service-name, NAT forwarding, and listener service registration.",
            _ => "Verify host[:port]/service-name, listener availability, and credentials."
        };

        if (providerErrorDetails.Length <= 1)
        {
            return $"{baseMessage} {hint}";
        }

        return $"{baseMessage} Provider details: {string.Join(" | ", providerErrorDetails)} {hint}";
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
            throw new InvalidOperationException("Oracle currently supports user name/password authentication only.");
        }

        if (string.IsNullOrWhiteSpace(connection.UserName) || string.IsNullOrWhiteSpace(connection.Password))
        {
            throw new InvalidOperationException("A user name and password are required for Oracle connections.");
        }

        var endpoint = ParseServerEndpoint(connection.ServerName);
        var serviceName = string.IsNullOrWhiteSpace(databaseName) ? endpoint.ServiceName : databaseName.Trim();

        var builder = new OracleConnectionStringBuilder
        {
            UserID = connection.UserName,
            Password = connection.Password,
            DataSource = BuildOracleDataSourceDescriptor(endpoint.Host, endpoint.Port, serviceName)
        };

        return builder.ConnectionString;
    }

    private static OracleEndpoint ParseServerEndpoint(string serverName)
    {
        var trimmed = serverName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new InvalidOperationException("A server name is required before connecting.");
        }

        if (trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            var closingBracket = trimmed.IndexOf(']');
            if (closingBracket <= 1)
            {
                throw new InvalidOperationException("Use Oracle host[:port]/service-name format (for IPv6, use [host]:port/service-name).");
            }

            var ipv6Host = trimmed[1..closingBracket].Trim();
            var remainder = closingBracket + 1 < trimmed.Length ? trimmed[(closingBracket + 1)..].Trim() : string.Empty;
            return ParseHostPortAndService(ipv6Host, remainder);
        }

        var slashIndex = trimmed.IndexOf('/');
        if (slashIndex <= 0 || slashIndex == trimmed.Length - 1)
        {
            throw new InvalidOperationException("Use Oracle host[:port]/service-name format.");
        }

        var hostAndPort = trimmed[..slashIndex].Trim();
        var serviceName = trimmed[(slashIndex + 1)..].Trim();
        if (string.IsNullOrWhiteSpace(hostAndPort) || string.IsNullOrWhiteSpace(serviceName))
        {
            throw new InvalidOperationException("Use Oracle host[:port]/service-name format.");
        }

        if (hostAndPort.Count(character => character == ':') > 1)
        {
            throw new InvalidOperationException("For IPv6 Oracle hosts, use [host]:port/service-name format.");
        }

        var host = hostAndPort;
        var port = DefaultPort;
        var separatorIndex = hostAndPort.LastIndexOf(':');
        if (separatorIndex > 0)
        {
            host = hostAndPort[..separatorIndex].Trim();
            var portText = hostAndPort[(separatorIndex + 1)..].Trim();
            if (!int.TryParse(portText, out port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid Oracle port number is required when using host:port/service-name format.");
            }
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new InvalidOperationException("A host name is required before connecting.");
        }

        return new OracleEndpoint(host, port, serviceName);
    }

    private static OracleEndpoint ParseHostPortAndService(string host, string remainder)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new InvalidOperationException("A host name is required before connecting.");
        }

        if (string.IsNullOrWhiteSpace(remainder) || !remainder.Contains('/'))
        {
            throw new InvalidOperationException("Use Oracle host[:port]/service-name format (for IPv6, use [host]:port/service-name).");
        }

        if (!remainder.StartsWith(":", StringComparison.Ordinal) && !remainder.StartsWith("/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Use Oracle host[:port]/service-name format (for IPv6, use [host]:port/service-name).");
        }

        var serviceSeparatorIndex = remainder.IndexOf('/');
        var portSegment = serviceSeparatorIndex > 0 ? remainder[..serviceSeparatorIndex].Trim() : string.Empty;
        var serviceName = serviceSeparatorIndex >= 0 ? remainder[(serviceSeparatorIndex + 1)..].Trim() : string.Empty;

        if (string.IsNullOrWhiteSpace(serviceName))
        {
            throw new InvalidOperationException("An Oracle service name is required in host[:port]/service-name format.");
        }

        var port = DefaultPort;
        if (!string.IsNullOrWhiteSpace(portSegment))
        {
            if (!portSegment.StartsWith(":", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Use Oracle host[:port]/service-name format (for IPv6, use [host]:port/service-name).");
            }

            var portText = portSegment[1..].Trim();
            if (!int.TryParse(portText, out port) || port <= 0 || port > 65535)
            {
                throw new InvalidOperationException("A valid Oracle port number is required when using host:port/service-name format.");
            }
        }

        return new OracleEndpoint(host, port, serviceName);
    }

    private static string BuildOracleDataSourceDescriptor(string host, int port, string serviceName)
    {
        var normalizedHost = host.Contains(':', StringComparison.Ordinal) && !host.StartsWith("[", StringComparison.Ordinal)
            ? $"[{host}]"
            : host;

        return $"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={normalizedHost})(PORT={port}))(CONNECT_DATA=(SERVICE_NAME={serviceName})(SERVER=DEDICATED)))";
    }

    private readonly record struct OracleEndpoint(string Host, int Port, string ServiceName);
}
