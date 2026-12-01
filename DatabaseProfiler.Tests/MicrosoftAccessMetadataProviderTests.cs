using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class MicrosoftAccessMetadataProviderTests
{
    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenAuthenticationIsUserNamePassword()
    {
        var provider = new MicrosoftAccessMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "C:\\Temp\\sample.accdb"
        };

        await AssertThrowsInvalidOperationAsync(() => provider.CanConnectAsync(connection, CancellationToken.None));
    }

    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenFilePathMissing()
    {
        var provider = new MicrosoftAccessMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = " "
        };

        await AssertThrowsInvalidOperationAsync(() => provider.CanConnectAsync(connection, CancellationToken.None));
    }

    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenFileExtensionIsNotAccess()
    {
        var provider = new MicrosoftAccessMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "C:\\Temp\\sample.txt"
        };

        await AssertThrowsInvalidOperationAsync(() => provider.CanConnectAsync(connection, CancellationToken.None));
    }

    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenPathIsNotUncOrDriveLetterBased()
    {
        var provider = new MicrosoftAccessMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "sample.accdb"
        };

        await AssertThrowsInvalidOperationAsync(() => provider.CanConnectAsync(connection, CancellationToken.None));
    }

    [TestMethod]
    public async Task CanConnectAsync_Throws_WhenFileDoesNotExist()
    {
        var provider = new MicrosoftAccessMetadataProvider();
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.MicrosoftAccess,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "C:\\Temp\\definitely-missing-file.accdb"
        };

        await AssertThrowsInvalidOperationAsync(() => provider.CanConnectAsync(connection, CancellationToken.None));
    }

    private static async Task AssertThrowsInvalidOperationAsync(Func<Task> action)
    {
        try
        {
            await action();
            Assert.Fail("Expected InvalidOperationException.");
        }
        catch (InvalidOperationException)
        {
        }
    }
}
