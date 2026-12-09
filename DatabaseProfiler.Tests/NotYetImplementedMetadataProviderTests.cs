using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class NotYetImplementedMetadataProviderTests
{
    [TestMethod]
    public async Task ListDatabasesAsync_ThrowsProviderException_WithProviderName()
    {
        var provider = new NotYetImplementedMetadataProvider(DatabaseProviderType.Oracle);
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Oracle,
            ServerName = "localhost"
        };

        try
        {
            await provider.ListDatabasesAsync(connection, CancellationToken.None);
            Assert.Fail("Expected DatabaseMetadataProviderException.");
        }
        catch (DatabaseMetadataProviderException ex)
        {
            StringAssert.Contains(ex.Message, "Oracle");
            Assert.IsInstanceOfType<NotSupportedException>(ex.InnerException);
        }
    }
}
