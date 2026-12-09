using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class DatabaseMetadataProviderResolver : IDatabaseMetadataProviderResolver
{
    private readonly SqlServerMetadataProvider _sqlServerProvider;
    private readonly PostgreSqlMetadataProvider _postgreSqlProvider;
    private readonly OracleMetadataProvider _oracleProvider;
    private readonly MySqlMetadataProvider _mySqlProvider;
    private readonly Db2MetadataProvider _db2Provider;
    private readonly MicrosoftAccessMetadataProvider _microsoftAccessProvider;
    private readonly SqliteMetadataProvider? _sqliteProvider;
    private readonly IReadOnlyDictionary<DatabaseProviderType, NotYetImplementedMetadataProvider> _notImplementedProviders;

    public DatabaseMetadataProviderResolver(
        SqlServerMetadataProvider sqlServerProvider,
        PostgreSqlMetadataProvider postgreSqlProvider,
        OracleMetadataProvider oracleProvider,
        MySqlMetadataProvider mySqlProvider,
        Db2MetadataProvider db2Provider,
        MicrosoftAccessMetadataProvider microsoftAccessProvider,
        IEnumerable<NotYetImplementedMetadataProvider> notImplementedProviders,
        SqliteMetadataProvider? sqliteProvider = null)
    {
        _sqlServerProvider = sqlServerProvider;
        _postgreSqlProvider = postgreSqlProvider;
        _oracleProvider = oracleProvider;
        _mySqlProvider = mySqlProvider;
        _db2Provider = db2Provider;
        _microsoftAccessProvider = microsoftAccessProvider;
        _sqliteProvider = sqliteProvider;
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

        if (connection.ProviderType == DatabaseProviderType.Oracle)
        {
            return _oracleProvider;
        }

        if (connection.ProviderType == DatabaseProviderType.MySql)
        {
            return _mySqlProvider;
        }

        if (connection.ProviderType == DatabaseProviderType.IBMDb2)
        {
            return _db2Provider;
        }

        if (connection.ProviderType == DatabaseProviderType.MicrosoftAccess)
        {
            return _microsoftAccessProvider;
        }

        if (connection.ProviderType == DatabaseProviderType.Sqlite && _sqliteProvider is not null)
        {
            return _sqliteProvider;
        }

        if (_notImplementedProviders.TryGetValue(connection.ProviderType, out var notImplementedProvider))
        {
            return notImplementedProvider;
        }

        throw new InvalidOperationException($"Unsupported database provider type '{connection.ProviderType}'.");
    }
}
