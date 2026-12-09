using System.Reflection;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class OracleObjectBrowserTests
{
    [TestMethod]
    [DataRow("View", "VIEW")]
    [DataRow("view", "VIEW")]
    [DataRow("Function", "FUNCTION")]
    [DataRow("function", "FUNCTION")]
    [DataRow("StoredProcedure", "PROCEDURE")]
    [DataRow("storedprocedure", "PACKAGE")]
    public void ResolveCandidateObjectTypes_ReturnsExpectedKinds(string objectKind, string expectedType)
    {
        var types = InvokeResolveCandidateObjectTypes(objectKind);

        Assert.IsTrue(types.Contains(expectedType, StringComparer.OrdinalIgnoreCase));
    }

    [TestMethod]
    [DataRow("Table")]
    [DataRow("Unknown")]
    [DataRow("")]
    public void ResolveCandidateObjectTypes_ReturnsEmptyForUnsupportedKinds(string objectKind)
    {
        var types = InvokeResolveCandidateObjectTypes(objectKind);

        Assert.AreEqual(0, types.Count);
    }

    [TestMethod]
    public void ResolveCandidateObjectTypes_StoredProcedureIncludesProcedureAndPackage()
    {
        var types = InvokeResolveCandidateObjectTypes("StoredProcedure");

        CollectionAssert.AreEquivalent(new[] { "PROCEDURE", "PACKAGE", "PACKAGE BODY" }, types.ToArray());
    }

    [TestMethod]
    public void QuoteIdentifier_DoubleQuotesAndEscapesOracleNames()
    {
        var quoteMethod = typeof(OracleMetadataProvider).GetMethod(
            "QuoteIdentifier",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(quoteMethod);

        var result = quoteMethod.Invoke(null, ["CUSTOM\"NAME"]);

        Assert.AreEqual("\"CUSTOM\"\"NAME\"", result);
    }

    private static IReadOnlyList<string> InvokeResolveCandidateObjectTypes(string objectKind)
    {
        var method = typeof(OracleMetadataProvider).GetMethod(
            "ResolveCandidateObjectTypes",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(method);

        var result = method.Invoke(null, [objectKind]) as IReadOnlyList<string>;
        Assert.IsNotNull(result);
        return result;
    }
}
