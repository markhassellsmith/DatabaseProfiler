using System.Reflection;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Scripting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ScriptExportSelectionTests
{
    [TestMethod]
    public void ParseSelectedObjectValues_HandlesSchemaLessAccessTableSelection()
    {
        var parser = typeof(ScriptExportService).GetMethod(
            "ParseSelectedObjectValues",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(parser);

        var result = ((IEnumerable<object>)parser.Invoke(null, [new[] { "Table|Customers" }])!)
            .ToArray();

        Assert.AreEqual(1, result.Length);

        var kind = result[0].GetType().GetProperty("Kind")?.GetValue(result[0]) as string;
        var schemaName = result[0].GetType().GetProperty("SchemaName")?.GetValue(result[0]) as string;
        var objectName = result[0].GetType().GetProperty("ObjectName")?.GetValue(result[0]) as string;

        Assert.AreEqual("Table", kind);
        Assert.AreEqual(string.Empty, schemaName);
        Assert.AreEqual("Customers", objectName);
    }

    [TestMethod]
    public void DetermineScriptFileExtension_UsesTxtForAccessNonSqlObjects()
    {
        var extensionResolver = typeof(ScriptExportService).GetMethod(
            "DetermineScriptFileExtension",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(extensionResolver);

        var extension = extensionResolver.Invoke(null, [DatabaseProviderType.MicrosoftAccess, "Form"]) as string;

        Assert.AreEqual("txt", extension);
    }

    [TestMethod]
    public void DetermineScriptFileExtension_UsesSqlForAccessQueryObjects()
    {
        var extensionResolver = typeof(ScriptExportService).GetMethod(
            "DetermineScriptFileExtension",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(extensionResolver);

        var extension = extensionResolver.Invoke(null, [DatabaseProviderType.MicrosoftAccess, "Query"]) as string;

        Assert.AreEqual("sql", extension);
    }

    [TestMethod]
    public void CreateScriptFilePath_OmitsSchemaPrefix_WhenSchemaIsMissing()
    {
        var pathBuilder = typeof(ScriptExportService).GetMethod(
            "CreateScriptFilePath",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(pathBuilder);

        var path = pathBuilder.Invoke(null, ["Forms", string.Empty, "Customers", "txt"]) as string;

        Assert.AreEqual("Forms/Customers.txt", path);
    }
}
