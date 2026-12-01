using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class DatabaseMetadataProviderResolver : IDatabaseMetadataProviderResolver
{
    private readonly SqlServerMetadataProvider _sqlServerProvider;
    private readonly PostgreSqlMetadataProvider _postgreSqlProvider;
    private readonly MySqlMetadataProvider _mySqlProvider;
    private readonly IReadOnlyDictionary<DatabaseProviderType, NotYetImplementedMetadataProvider> _notImplementedProviders;

    public DatabaseMetadataProviderResolver(
        SqlServerMetadataProvider sqlServerProvider,
        PostgreSqlMetadataProvider postgreSqlProvider,
        MySqlMetadataProvider mySqlProvider,
        IEnumerable<NotYetImplementedMetadataProvider> notImplementedProviders)
    {
        _sqlServerProvider = sqlServerProvider;
        _postgreSqlProvider = postgreSqlProvider;
        _mySqlProvider = mySqlProvider;
        _notImplementedProviders = notImplementedProviders.ToDictionary(provider => provider.ProviderType);
    }

    public IDatabaseMetadataProvider Resolve(ConnectionSessionModel connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (connection.ProviderType == DatabaseProviderType.SqlServer)
        {
            return _sqlServerProvider;
        }

        if (connection.ProviderType == DatabaseProviderType.PostgreSql)
        {
            return _postgreSqlProvider;
        }

        if (connection.ProviderType == DatabaseProviderType.MySql)
        {
            return _mySqlProvider;
        }

        if (_notImplementedProviders.TryGetValue(connection.ProviderType, out var notImplementedProvider))
        {
            return notImplementedProvider;
        }

        throw new InvalidOperationException($"Unsupported database provider type '{connection.ProviderType}'.");
    }
}
