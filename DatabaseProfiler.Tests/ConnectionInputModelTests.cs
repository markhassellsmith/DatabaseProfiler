using DatabaseProfiler.App.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ConnectionInputModelTests
{
    [TestMethod]
    public void ConnectionInputModel_DefaultsToSqlServerProvider()
    {
        var model = new ConnectionInputModel();

        Assert.AreEqual(DatabaseProviderType.SqlServer, model.ProviderType);
    }
}
