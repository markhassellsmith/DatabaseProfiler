using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class OracleMetadataProviderTests
{
    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenWindowsAuthenticationIsSelected()
    {
        var provider = new OracleMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "localhost:1521/FREEPDB1",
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
        var provider = new OracleMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "localhost:1521/FREEPDB1",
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

    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenServiceNameMissingFromServer()
    {
        var provider = new OracleMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "localhost",
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            UserName = "system",
            Password = "secret"
        };

        try
        {
            await provider.CanConnectAsync(connection, CancellationToken.None);
            Assert.Fail("Expected InvalidOperationException.");
        }
        catch (InvalidOperationException ex)
        {
            StringAssert.Contains(ex.Message, "host[:port]/service-name");
        }
    }
}
