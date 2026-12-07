using System.Reflection;
using DatabaseProfiler.App.Services.Discovery.Providers;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SqlServerConstraintDiscoveryTests
{
    [TestMethod]
    public void JoinColumnNames_PreservesOrdinalColumnOrder()
    {
        var joiner = typeof(SqlServerMetadataProvider).Assembly
            .GetType("DatabaseProfiler.App.Services.Discovery.Providers.SqlServerConstraintDiscovery")
            ?.GetMethod("JoinColumnNames", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(joiner);

        var result = joiner.Invoke(null, [new[] { "CustomerId", "OrderId" }]) as string;

        Assert.AreEqual("CustomerId, OrderId", result);
    }

    [TestMethod]
    public void SqlServerConstraintDiscovery_SourceDoesNotUseVersionDependentStringAgg()
    {
        var discoveryType = typeof(SqlServerMetadataProvider).Assembly
            .GetType("DatabaseProfiler.App.Services.Discovery.Providers.SqlServerConstraintDiscovery");

        Assert.IsNotNull(discoveryType);
        Assert.IsFalse(discoveryType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Any(method => method.Name.Contains("StringAgg", StringComparison.OrdinalIgnoreCase)));
    }
}
