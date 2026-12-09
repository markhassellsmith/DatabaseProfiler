using System.Reflection;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class OracleMetadataProviderConnectionStringTests
{
    [TestMethod]
    public void BuildConnectionString_UsesServerServiceName_WhenDatabaseNameNotProvided()
    {
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "dbhost:1522/FREEPDB1",
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            UserName = "system",
            Password = "secret"
        };

        var connectionString = InvokeBuildConnectionString(connection, null);
        var normalized = connectionString.ToUpperInvariant();

        StringAssert.Contains(normalized, "HOST=DBHOST");
        StringAssert.Contains(normalized, "PORT=1522");
        StringAssert.Contains(normalized, "SERVICE_NAME=FREEPDB1");
    }

    [TestMethod]
    public void BuildConnectionString_UsesDatabaseNameOverride_WhenProvided()
    {
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "dbhost:1521/FREEPDB1",
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            UserName = "system",
            Password = "secret"
        };

        var connectionString = InvokeBuildConnectionString(connection, "APPPDB");
        var normalized = connectionString.ToUpperInvariant();

        StringAssert.Contains(normalized, "SERVICE_NAME=APPPDB");
    }

    [TestMethod]
    public void BuildConnectionString_FormatsBracketedIpv6Host_ForDescriptor()
    {
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "[fe80::1]:1521/FREEPDB1",
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            UserName = "system",
            Password = "secret"
        };

        var connectionString = InvokeBuildConnectionString(connection, null);
        var normalized = connectionString.ToUpperInvariant();

        StringAssert.Contains(normalized, "HOST=[FE80::1]");
        StringAssert.Contains(normalized, "SERVICE_NAME=FREEPDB1");
    }

    private static string InvokeBuildConnectionString(ConnectionSessionModel connection, string? databaseName)
    {
        var method = typeof(OracleMetadataProvider).GetMethod(
            "BuildConnectionString",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(method);

        var result = method.Invoke(null, [connection, databaseName]) as string;
        Assert.IsFalse(string.IsNullOrWhiteSpace(result));
        return result!;
    }
}
