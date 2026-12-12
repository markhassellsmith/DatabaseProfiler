using System.Data;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Oracle.ManagedDataAccess.Client;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class OracleMetadataProvider : IDatabaseMetadataProvider
{
    private const int DefaultPort = 1521;

    private const string ExcludedSystemOwners = "'SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS'";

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
            throw new DatabaseMetadataProviderException($"Table discovery failed: {FormatOracleMetadataError(ex)}", ex);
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
            throw new DatabaseMetadataProviderException($"Column discovery failed: {FormatOracleMetadataError(ex)}", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);

        try
        {
            await using var sqlConnection = new OracleConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);

            var views = await LoadObjectEntriesAsync(sqlConnection, $"""
                SELECT owner, object_name
                FROM (
                    SELECT o.owner, o.object_name
                    FROM all_objects o
                    WHERE o.object_type = 'VIEW'
                      AND o.owner NOT IN ({ExcludedSystemOwners})
                    UNION
                    SELECT s.owner, s.synonym_name
                    FROM all_synonyms s
                    INNER JOIN all_objects o
                        ON o.owner = s.table_owner
                       AND o.object_name = s.table_name
                    WHERE s.owner = SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')
                      AND o.object_type = 'VIEW'
                      AND o.owner NOT IN ({ExcludedSystemOwners})
                )
                ORDER BY owner, object_name
                """, cancellationToken);

            var functions = await LoadObjectEntriesAsync(sqlConnection, $"""
                SELECT owner, object_name
                FROM (
                    SELECT o.owner, o.object_name
                    FROM all_objects o
                    WHERE o.object_type = 'FUNCTION'
                      AND o.owner NOT IN ({ExcludedSystemOwners})
                    UNION
                    SELECT s.owner, s.synonym_name
                    FROM all_synonyms s
                    INNER JOIN all_objects o
                        ON o.owner = s.table_owner
                       AND o.object_name = s.table_name
                    WHERE s.owner = SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')
                      AND o.object_type = 'FUNCTION'
                      AND o.owner NOT IN ({ExcludedSystemOwners})
                )
                ORDER BY owner, object_name
                """, cancellationToken);

            var procedures = await LoadObjectEntriesAsync(sqlConnection, $"""
                SELECT owner, object_name
                FROM (
                    SELECT o.owner, o.object_name
                    FROM all_objects o
                    WHERE o.object_type = 'PROCEDURE'
                      AND o.owner NOT IN ({ExcludedSystemOwners})
                    UNION
                    SELECT s.owner, s.synonym_name
                    FROM all_synonyms s
                    INNER JOIN all_objects o
                        ON o.owner = s.table_owner
                       AND o.object_name = s.table_name
                    WHERE s.owner = SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')
                      AND o.object_type = 'PROCEDURE'
                      AND o.owner NOT IN ({ExcludedSystemOwners})
                )
                ORDER BY owner, object_name
                """, cancellationToken);

            var packages = await LoadObjectEntriesAsync(sqlConnection, $"""
                SELECT owner, object_name
                FROM all_objects o
                WHERE o.object_type = 'PACKAGE'
                  AND o.owner NOT IN ({ExcludedSystemOwners})
                ORDER BY owner, object_name
                """, cancellationToken);

            var packageBodies = await LoadObjectEntriesAsync(sqlConnection, $"""
                SELECT owner, object_name
                FROM all_objects o
                WHERE o.object_type = 'PACKAGE BODY'
                  AND o.owner NOT IN ({ExcludedSystemOwners})
                ORDER BY owner, object_name
                """, cancellationToken);

            var allProcedures = procedures.Concat(packages).Concat(packageBodies).Distinct(new SchemaObjectEntryModelEqualityComparer()).ToList();
            var triggers = await LoadTriggersAsync(sqlConnection, cancellationToken);
            var objectLevelTriggers = triggers
                .Where(trigger => string.Equals(trigger.TriggerScope, "Object", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var databaseLevelTriggers = triggers
                .Where(trigger => string.Equals(trigger.TriggerScope, "Database", StringComparison.OrdinalIgnoreCase))
                .ToArray();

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
                StoredProcedureCount = allProcedures.Count,
                StoredProcedures = allProcedures,
                UserDefinedTypeCount = 0,
                UserDefinedTypes = [],
                ObjectLevelTriggerCount = objectLevelTriggers.Length,
                ObjectLevelTriggers = objectLevelTriggers,
                DatabaseLevelTriggerCount = databaseLevelTriggers.Length,
                DatabaseLevelTriggers = databaseLevelTriggers,
                ServerLevelTriggerCount = 0,
                ServerLevelTriggers = []
            };
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Object discovery failed: {FormatOracleMetadataError(ex)}", ex);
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

            var candidateObjectTypes = ResolveCandidateObjectTypes(objectKind);

            if (candidateObjectTypes.Count == 0)
            {
                return null;
            }

            var referencesToTry = new List<(string SchemaName, string ObjectName)>
            {
                (objectSchemaName, objectName)
            };

            var synonymTarget = await ResolveSynonymTargetAsync(sqlConnection, objectSchemaName, objectName, cancellationToken);
            if (synonymTarget.HasValue)
            {
                referencesToTry.Add(synonymTarget.Value);
            }

            foreach (var reference in referencesToTry.Distinct())
            {
                if (candidateObjectTypes.Contains("VIEW", StringComparer.OrdinalIgnoreCase))
                {
                    var viewText = await LoadViewTextAsync(sqlConnection, reference.SchemaName, reference.ObjectName, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(viewText))
                    {
                        return $"CREATE OR REPLACE VIEW {QuoteIdentifier(reference.SchemaName)}.{QuoteIdentifier(reference.ObjectName)} AS\n{viewText.Trim()};";
                    }
                }

                foreach (var objectType in candidateObjectTypes)
                {
                    try
                    {
                        var script = await LoadObjectScriptAsync(sqlConnection, objectType, reference.SchemaName, reference.ObjectName, cancellationToken);
                        if (!string.IsNullOrWhiteSpace(script))
                        {
                            return script;
                        }
                    }
                    catch (OracleException ex) when (ex.Number == 31603)
                    {
                    }
                }
            }

            return null;
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Script discovery failed: {FormatOracleMetadataError(ex)}", ex);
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
            throw new DatabaseMetadataProviderException($"Relationship discovery failed: {FormatOracleMetadataError(ex)}", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await OracleConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Constraint discovery failed: {FormatOracleMetadataError(ex)}", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = new OracleConnection(BuildConnectionString(connection, databaseName));
            await sqlConnection.OpenAsync(cancellationToken);
            return await LoadTriggersAsync(sqlConnection, cancellationToken);
        }
        catch (OracleException ex)
        {
            throw new DatabaseMetadataProviderException($"Trigger discovery failed: {FormatOracleMetadataError(ex)}", ex);
        }
    }

    private static async Task<IReadOnlyList<SchemaTriggerModel>> LoadTriggersAsync(
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var triggers = new List<SchemaTriggerModel>();

        await using var command = sqlConnection.CreateCommand();
        command.BindByName = true;
        command.CommandText = $"""
            SELECT owner,
                   trigger_name,
                   table_name,
                   triggering_event,
                   trigger_type,
                   status,
                   base_object_type
            FROM all_triggers
            WHERE owner NOT IN ({ExcludedSystemOwners})
            ORDER BY owner, NVL(table_name, trigger_name), trigger_name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var owner = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            var triggerName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            var tableName = reader.IsDBNull(2) ? null : reader.GetString(2);
            var triggeringEvent = reader.IsDBNull(3) ? null : reader.GetString(3);
            var triggerType = reader.IsDBNull(4) ? null : reader.GetString(4);
            var status = reader.IsDBNull(5) ? null : reader.GetString(5);
            var baseObjectType = reader.IsDBNull(6) ? null : reader.GetString(6);

            var triggerScope = string.Equals(baseObjectType, "SCHEMA", StringComparison.OrdinalIgnoreCase)
                || string.Equals(baseObjectType, "DATABASE", StringComparison.OrdinalIgnoreCase)
                    ? "Database"
                    : "Object";

            triggers.Add(new SchemaTriggerModel
            {
                SchemaName = owner,
                Name = triggerName,
                TableName = triggerScope == "Object" ? tableName : null,
                TriggerEvent = triggeringEvent,
                TriggerTiming = ResolveOracleTriggerTiming(triggerType),
                TriggerLevel = ResolveOracleTriggerLevel(triggerType),
                IsEnabled = !string.Equals(status, "DISABLED", StringComparison.OrdinalIgnoreCase),
                TriggerScope = triggerScope
            });
        }

        return triggers
            .OrderBy(trigger => trigger.SchemaName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(trigger => trigger.TableName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(trigger => trigger.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? ResolveOracleTriggerTiming(string? triggerType)
    {
        if (string.IsNullOrWhiteSpace(triggerType))
        {
            return null;
        }

        if (triggerType.StartsWith("BEFORE", StringComparison.OrdinalIgnoreCase))
        {
            return "BEFORE";
        }

        if (triggerType.StartsWith("AFTER", StringComparison.OrdinalIgnoreCase))
        {
            return "AFTER";
        }

        if (triggerType.StartsWith("INSTEAD OF", StringComparison.OrdinalIgnoreCase))
        {
            return "INSTEAD OF";
        }

        return null;
    }

    private static string? ResolveOracleTriggerLevel(string? triggerType)
    {
        if (string.IsNullOrWhiteSpace(triggerType))
        {
            return null;
        }

        if (triggerType.Contains("EACH ROW", StringComparison.OrdinalIgnoreCase))
        {
            return "ROW";
        }

        if (triggerType.Contains("STATEMENT", StringComparison.OrdinalIgnoreCase))
        {
            return "STATEMENT";
        }

        return null;
    }

    private static async Task<string?> LoadObjectScriptAsync(
        OracleConnection sqlConnection,
        string objectType,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        // For packages, try to load both SPEC and BODY
        if (objectType.Equals("PACKAGE", StringComparison.OrdinalIgnoreCase))
        {
            var spec = await LoadPackageComponentAsync(sqlConnection, "PACKAGE", objectSchemaName, objectName, cancellationToken);
            var body = await LoadPackageComponentAsync(sqlConnection, "PACKAGE BODY", objectSchemaName, objectName, cancellationToken);

            if (!string.IsNullOrWhiteSpace(spec) && !string.IsNullOrWhiteSpace(body))
            {
                return $"{spec.Trim()}\n/\n\n{body.Trim()}";
            }

            return !string.IsNullOrWhiteSpace(spec) ? spec.Trim() : body?.Trim();
        }

        return await LoadPackageComponentAsync(sqlConnection, objectType, objectSchemaName, objectName, cancellationToken);
    }

    private static async Task<string?> LoadPackageComponentAsync(
        OracleConnection sqlConnection,
        string objectType,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.BindByName = true;
        command.CommandText = "SELECT DBMS_METADATA.GET_DDL(:ObjectType, :ObjectName, :SchemaName) FROM dual";
        command.Parameters.Add(new OracleParameter("ObjectType", OracleDbType.Varchar2, ResolveMetadataObjectType(objectType), ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("ObjectName", OracleDbType.Varchar2, objectName, ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("SchemaName", OracleDbType.Varchar2, objectSchemaName, ParameterDirection.Input));

        try
        {
            var ddl = await command.ExecuteScalarAsync(cancellationToken);
            if (ddl is null || ddl is DBNull)
            {
                return null;
            }

            var script = Convert.ToString(ddl);
            return string.IsNullOrWhiteSpace(script) ? null : script.Trim();
        }
        catch (OracleException ex) when (ex.Number == 31603 || ex.Number == 2289)
        {
            // Object not found or insufficient privileges
            return null;
        }
    }

    private static string ResolveMetadataObjectType(string objectType)
    {
        return objectType.ToUpperInvariant() switch
        {
            "PACKAGE BODY" => "PACKAGE_BODY",
            "TRIGGER" => "TRIGGER",
            _ => objectType
        };
    }

    private static IReadOnlyList<string> ResolveCandidateObjectTypes(string? objectKind)
    {
        return objectKind?.ToUpperInvariant() switch
        {
            "VIEW" => ["VIEW"],
            "FUNCTION" => ["FUNCTION"],
            "STOREDPROCEDURE" => ["PROCEDURE", "PACKAGE", "PACKAGE BODY"],
            "TRIGGER" => ["TRIGGER"],
            _ => []
        };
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

    private static async Task<(string SchemaName, string ObjectName)?> ResolveSynonymTargetAsync(
        OracleConnection sqlConnection,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.BindByName = true;
        command.CommandText = """
            SELECT table_owner, table_name
            FROM (
                SELECT table_owner, table_name,
                       CASE WHEN owner = :SchemaName THEN 0 ELSE 1 END AS owner_rank
                FROM all_synonyms
                WHERE synonym_name = :ObjectName
                  AND owner IN (:SchemaName, 'PUBLIC')
            )
            WHERE table_owner IS NOT NULL
              AND table_name IS NOT NULL
            ORDER BY owner_rank
            FETCH FIRST 1 ROWS ONLY
            """;
        command.Parameters.Add("SchemaName", OracleDbType.Varchar2).Value = objectSchemaName;
        command.Parameters.Add("ObjectName", OracleDbType.Varchar2).Value = objectName;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetString(1));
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
        var providerErrorDetails = ex.Errors
            .Cast<OracleError>()
            .Select(error => $"ORA-{error.Number:00000}: {error.Message}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var baseMessage = providerErrorDetails.FirstOrDefault()
            ?? $"ORA-{ex.Number:00000}: {ex.Message}";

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

    private static string FormatOracleMetadataError(OracleException ex)
    {
        var providerErrorDetails = ex.Errors
            .Cast<OracleError>()
            .Select(error => $"ORA-{error.Number:00000}: {error.Message}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var baseMessage = providerErrorDetails.FirstOrDefault()
            ?? $"ORA-{ex.Number:00000}: {ex.Message}";

        var hint = ex.Number switch
        {
            942 => "The connected account cannot see the target object or dictionary view. Verify grants and synonyms for the selected schema.",
            1031 => "Insufficient privileges. Grant access to object metadata (ALL_* views) and DBMS_METADATA where required.",
            31603 => "The object definition is not available via DBMS_METADATA for this account or object type.",
            _ => "Verify object visibility and metadata privileges for the connected account."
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

file sealed class SchemaObjectEntryModelEqualityComparer : IEqualityComparer<SchemaObjectEntryModel>
{
    public bool Equals(SchemaObjectEntryModel? x, SchemaObjectEntryModel? y)
    {
        if (ReferenceEquals(x, y))
            return true;
        if (x is null || y is null)
            return false;
        return x.SchemaName == y.SchemaName && x.Name == y.Name;
    }

    public int GetHashCode(SchemaObjectEntryModel obj)
    {
        return HashCode.Combine(obj.SchemaName, obj.Name);
    }
}
