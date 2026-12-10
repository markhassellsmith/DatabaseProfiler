using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class NotYetImplementedMetadataProvider : IDatabaseMetadataProvider
{
    public NotYetImplementedMetadataProvider(DatabaseProviderType providerType)
    {
        ProviderType = providerType;
    }

    public DatabaseProviderType ProviderType { get; }

    public Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(ConnectionSessionModel connection, string databaseName, string schemaName, string tableName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            // Phase 2: Implement trigger discovery
            return [];
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException("Trigger discovery failed.", ex);
        }
    }

    private DatabaseMetadataProviderException CreateNotAvailableException()
    {
        var providerName = DatabaseProviderCapabilities.GetDisplayName(ProviderType);
        return new DatabaseMetadataProviderException($"{providerName} is not available in this release yet.", new NotSupportedException(providerName));
    }
}
