using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public interface IDatabaseMetadataProvider
{
    DatabaseProviderType ProviderType { get; }

    Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken);

    Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken);

    Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken);

    Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken);

    Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken);

    Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        ScriptDialectOption scriptDialect,
        CancellationToken cancellationToken)
    {
        return DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, cancellationToken);
    }

    Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken);

    Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken);

    Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken);
}
