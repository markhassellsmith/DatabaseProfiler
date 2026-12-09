using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class DatabaseMetadataProviderResolverTests
{
    [TestMethod]
    public void Resolve_ReturnsSqlServerProvider_ForSqlServerProviderType()
    {
        var sqlServerProvider = new SqlServerMetadataProvider();
        var resolver = CreateResolver(sqlServerProvider, new PostgreSqlMetadataProvider(), new OracleMetadataProvider(), new MySqlMetadataProvider(), new Db2MetadataProvider(), new MicrosoftAccessMetadataProvider());
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.SqlServer
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(sqlServerProvider, provider);
    }

    [TestMethod]
    public void Resolve_ReturnsPostgreSqlProvider_ForPostgreSqlProviderType()
    {
        var postgreSqlProvider = new PostgreSqlMetadataProvider();
        var resolver = CreateResolver(new SqlServerMetadataProvider(), postgreSqlProvider, new OracleMetadataProvider(), new MySqlMetadataProvider(), new Db2MetadataProvider(), new MicrosoftAccessMetadataProvider());
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.PostgreSql
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(postgreSqlProvider, provider);
    }

    [TestMethod]
    public void Resolve_ReturnsOracleProvider_ForOracleProviderType()
    {
        var oracleProvider = new OracleMetadataProvider();
        var resolver = CreateResolver(new SqlServerMetadataProvider(), new PostgreSqlMetadataProvider(), oracleProvider, new MySqlMetadataProvider(), new Db2MetadataProvider(), new MicrosoftAccessMetadataProvider());
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(oracleProvider, provider);
    }

    [TestMethod]
    public void Resolve_ReturnsMySqlProvider_ForMySqlProviderType()
    {
        var mySqlProvider = new MySqlMetadataProvider();
        var resolver = CreateResolver(new SqlServerMetadataProvider(), new PostgreSqlMetadataProvider(), new OracleMetadataProvider(), mySqlProvider, new Db2MetadataProvider(), new MicrosoftAccessMetadataProvider());
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MySql
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(mySqlProvider, provider);
    }

    [TestMethod]
    public void Resolve_ReturnsDb2Provider_ForDb2ProviderType()
    {
        var db2Provider = new Db2MetadataProvider();
        var resolver = CreateResolver(new SqlServerMetadataProvider(), new PostgreSqlMetadataProvider(), new OracleMetadataProvider(), new MySqlMetadataProvider(), db2Provider, new MicrosoftAccessMetadataProvider());
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.IBMDb2
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(db2Provider, provider);
    }

    [TestMethod]
    public void Resolve_ReturnsMicrosoftAccessProvider_ForMicrosoftAccessProviderType()
    {
        var microsoftAccessProvider = new MicrosoftAccessMetadataProvider();
        var resolver = CreateResolver(new SqlServerMetadataProvider(), new PostgreSqlMetadataProvider(), new OracleMetadataProvider(), new MySqlMetadataProvider(), new Db2MetadataProvider(), microsoftAccessProvider);
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(microsoftAccessProvider, provider);
    }

    [TestMethod]
    public void Resolve_ReturnsSqliteProvider_ForSqliteProviderType()
    {
        var sqliteProvider = new SqliteMetadataProvider();
        var resolver = CreateResolver(
            new SqlServerMetadataProvider(),
            new PostgreSqlMetadataProvider(),
            new OracleMetadataProvider(),
            new MySqlMetadataProvider(),
            new Db2MetadataProvider(),
            new MicrosoftAccessMetadataProvider(),
            sqliteProvider);
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Sqlite
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(sqliteProvider, provider);
    }

    [TestMethod]
    public void Resolve_ThrowsForUnsupportedProviderType()
    {
        var resolver = CreateResolver(new SqlServerMetadataProvider(), new PostgreSqlMetadataProvider(), new OracleMetadataProvider(), new MySqlMetadataProvider(), new Db2MetadataProvider(), new MicrosoftAccessMetadataProvider());
        var connection = new ConnectionSessionModel
        {
            ProviderType = (DatabaseProviderType)999
        };

        try
        {
            _ = resolver.Resolve(connection);
            Assert.Fail("Expected InvalidOperationException for unsupported provider type.");
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static DatabaseMetadataProviderResolver CreateResolver(
        SqlServerMetadataProvider sqlServerProvider,
        PostgreSqlMetadataProvider postgreSqlProvider,
        OracleMetadataProvider oracleProvider,
        MySqlMetadataProvider mySqlProvider,
        Db2MetadataProvider db2Provider,
        MicrosoftAccessMetadataProvider microsoftAccessProvider,
        SqliteMetadataProvider? sqliteProvider = null)
    {
        var placeholders = new[]
        {
            new NotYetImplementedMetadataProvider(DatabaseProviderType.Sqlite)
        };

        return new DatabaseMetadataProviderResolver(sqlServerProvider, postgreSqlProvider, oracleProvider, mySqlProvider, db2Provider, microsoftAccessProvider, placeholders, sqliteProvider);
    }
}