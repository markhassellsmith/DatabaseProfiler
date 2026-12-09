using System.Reflection;
using DatabaseProfiler.App.Services.Discovery.Providers;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class OracleMetadataProviderScriptTests
{
    [TestMethod]
    [DataRow("PACKAGE BODY", "PACKAGE_BODY")]
    [DataRow("PACKAGE", "PACKAGE")]
    [DataRow("PROCEDURE", "PROCEDURE")]
    public void ResolveMetadataObjectType_UsesDbmsMetadataNames(string catalogType, string expected)
    {
        var resolver = typeof(OracleMetadataProvider).GetMethod(
            "ResolveMetadataObjectType",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(resolver);

        var actual = resolver.Invoke(null, [catalogType]) as string;

        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    public void ResolveCandidateObjectTypes_ForStoredProcedurePreservesAllCatalogTypes()
    {
        var resolver = typeof(OracleMetadataProvider).GetMethod(
            "ResolveCandidateObjectTypes",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(resolver);

        var actual = (IReadOnlyList<string>)resolver.Invoke(null, ["StoredProcedure"])!;

        CollectionAssert.AreEqual(new[] { "PROCEDURE", "PACKAGE", "PACKAGE BODY" }, actual.ToArray());
    }
}
