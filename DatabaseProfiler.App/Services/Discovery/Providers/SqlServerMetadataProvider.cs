using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class SqlServerMetadataProvider : IDatabaseMetadataProvider
{
    public DatabaseProviderType ProviderType => DatabaseProviderType.SqlServer;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before connecting.");
        }

        try
        {
            await using var sqlConnection = new SqlConnection(connection.BuildConnectionString());
            await sqlConnection.OpenAsync(cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException("Connection validation failed.", ex);
        }
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before database discovery can run.");
        }

        var databaseNames = new List<string>();

        try
        {
            await using var sqlConnection = new SqlConnection(connection.BuildConnectionString());
            await sqlConnection.OpenAsync(cancellationToken);

            await using var command = sqlConnection.CreateCommand();
            command.CommandText = "SELECT name FROM sys.databases WHERE state_desc = 'ONLINE' ORDER BY name;";

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                databaseNames.Add(reader.GetString(0));
            }
        }
        catch (SqlException ex)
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
            return await SqlServerTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken);
        }
        catch (SqlException ex)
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
            return await SqlServerTableAndColumnDiscovery.LoadColumnsAsync(connection, databaseName, schemaName, tableName, cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException("Column discovery failed.", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await SqlServerObjectAndScriptDiscovery.DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
        }
        catch (SqlException ex)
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
            return await SqlServerObjectAndScriptDiscovery.DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException("Script discovery failed.", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await SqlServerRelationshipDiscovery.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException("Relationship discovery failed.", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            return await SqlServerConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException(
                $"Constraint discovery failed: {ex.Message} (SQL Server error {ex.Number}).",
                ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            // Note: The actual separation by scope happens in DiscoverObjectBrowserAsync
            // This method returns all triggers combined for direct access scenarios
            var (objectLevel, databaseLevel, serverLevel) = await SqlServerObjectAndScriptDiscovery.DiscoverTriggersAsync(connection, databaseName, cancellationToken);

            var allTriggers = new List<SchemaTriggerModel>();
            allTriggers.AddRange(objectLevel);
            allTriggers.AddRange(databaseLevel);
            allTriggers.AddRange(serverLevel);

            return allTriggers;
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException("Trigger discovery failed.", ex);
        }
    }
}
