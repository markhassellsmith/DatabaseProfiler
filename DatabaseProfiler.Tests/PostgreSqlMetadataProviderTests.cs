using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class PostgreSqlMetadataProviderTests
{
    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenWindowsAuthenticationIsSelected()
    {
        var provider = new PostgreSqlMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.PostgreSql,
            ServerName = "localhost",
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
        };

        try
        {
            await provider.CanConnectAsync(connection, CancellationToken.None);
            Assert.Fail("Expected InvalidOperationException.");
        }
        catch (InvalidOperationException ex)
        {
            StringAssert.Contains(ex.Message, "user name/password authentication only");
        }
    }

    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenCredentialsMissing()
    {
        var provider = new PostgreSqlMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.PostgreSql,
            ServerName = "localhost",
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            UserName = "",
            Password = ""
        };

        try
        {
            await provider.CanConnectAsync(connection, CancellationToken.None);
            Assert.Fail("Expected InvalidOperationException.");
        }
        catch (InvalidOperationException ex)
        {
            StringAssert.Contains(ex.Message, "user name and password are required");
        }
    }
}
