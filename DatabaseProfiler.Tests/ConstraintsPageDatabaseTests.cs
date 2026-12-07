using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.Tests.TestDoubles;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ConstraintsPageDatabaseTests
{
    [TestMethod]
    public void ResolveDatabaseName_PrefersPostedDatabase()
    {
        var result = ConnectionSessionState.ResolveDatabaseName(" PostedDb ", "SessionDb");

        Assert.AreEqual("PostedDb", result);
    }

    [TestMethod]
    public void ResolveDatabaseName_FallsBackToSessionDatabase()
    {
        var session = new InMemorySession();
        session.SetConnection(new ConnectionSessionModel { SelectedDatabaseName = "SessionDb" });

        var result = session.ResolveDatabaseName(" ");

        Assert.AreEqual("SessionDb", result);
    }

    [TestMethod]
    public void ResolveDatabaseName_ReturnsNullWhenNeitherValueExists()
    {
        Assert.IsNull(ConnectionSessionState.ResolveDatabaseName((string?)null, (string?)null));
    }
}
