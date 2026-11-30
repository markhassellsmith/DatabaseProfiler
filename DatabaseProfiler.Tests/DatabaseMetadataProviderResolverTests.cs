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
        var resolver = CreateResolver(sqlServerProvider, new PostgreSqlMetadataProvider());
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
        var resolver = CreateResolver(new SqlServerMetadataProvider(), postgreSqlProvider);
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.PostgreSql
        };

        var provider = resolver.Resolve(connection);

        Assert.AreSame(postgreSqlProvider, provider);
    }

    [TestMethod]
    public void Resolve_ThrowsForUnsupportedProviderType()
    {
        var resolver = CreateResolver(new SqlServerMetadataProvider(), new PostgreSqlMetadataProvider());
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

    private static DatabaseMetadataProviderResolver CreateResolver(SqlServerMetadataProvider sqlServerProvider, PostgreSqlMetadataProvider postgreSqlProvider)
    {
        var placeholders = new[]
        {
            new NotYetImplementedMetadataProvider(DatabaseProviderType.Oracle),
            new NotYetImplementedMetadataProvider(DatabaseProviderType.MySql),
            new NotYetImplementedMetadataProvider(DatabaseProviderType.Sqlite)
        };

        return new DatabaseMetadataProviderResolver(sqlServerProvider, postgreSqlProvider, placeholders);
    }
}