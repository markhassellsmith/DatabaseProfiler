using DatabaseProfiler.App.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SchemaTableModelTests
{
    [TestMethod]
    public void DisplayName_ReturnsSchemaQualifiedName_WhenSchemaPresent()
    {
        var model = new SchemaTableModel
        {
            SchemaName = "sales",
            Name = "orders"
        };

        Assert.AreEqual("sales.orders", model.DisplayName);
    }

    [TestMethod]
    public void SelectionValue_UsesPipeSeparator_WhenSchemaPresent()
    {
        var model = new SchemaTableModel
        {
            SchemaName = "sales",
            Name = "orders"
        };

        Assert.AreEqual("sales|orders", model.SelectionValue);
    }

    [TestMethod]
    public void DisplayName_ReturnsName_WhenSchemaMissing()
    {
        var model = new SchemaTableModel
        {
            SchemaName = string.Empty,
            Name = "orders"
        };

        Assert.AreEqual("orders", model.DisplayName);
        Assert.AreEqual("orders", model.SelectionValue);
    }
}
