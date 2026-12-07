using System.Reflection;
using DatabaseProfiler.App.Pages.Constraints;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ConstraintsPageDatabaseTests
{
    [TestMethod]
    public void ResolveDatabaseName_PrefersPostedDatabase()
    {
        var resolver = typeof(IndexModel).GetMethod(
            "ResolveDatabaseName",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(resolver);

        var result = resolver.Invoke(null, [" PostedDb ", "SessionDb"]);

        Assert.AreEqual("PostedDb", result);
    }

    [TestMethod]
    public void ResolveDatabaseName_FallsBackToSessionDatabase()
    {
        var resolver = typeof(IndexModel).GetMethod(
            "ResolveDatabaseName",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(resolver);

        var result = resolver.Invoke(null, [null, " SessionDb "]);

        Assert.AreEqual("SessionDb", result);
    }

    [TestMethod]
    public void ResolveDatabaseName_ReturnsNullWhenNeitherValueExists()
    {
        var resolver = typeof(IndexModel).GetMethod(
            "ResolveDatabaseName",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(resolver);

        var result = resolver.Invoke(null, [null, null]);

        Assert.IsNull(result);
    }
}
