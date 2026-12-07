using DatabaseProfiler.App.ViewComponents;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ContextBreadcrumbViewModelTests
{
    [TestMethod]
    public void ObjectKindDisplay_ReturnsUserDefinedTypeLabel()
    {
        var model = new ContextBreadcrumbViewModel
        {
            ObjectKind = "UserDefinedType"
        };

        Assert.AreEqual("User-Defined Type", model.ObjectKindDisplay);
    }

    [TestMethod]
    public void SchemaDisplayName_ReturnsAllSchemas_WhenSelectionMissing()
    {
        var model = new ContextBreadcrumbViewModel();

        Assert.AreEqual("All Schemas", model.SchemaDisplayName);
    }

    [TestMethod]
    public void SchemaDisplayName_ReturnsNoSchemas_ForExplicitEmptySelection()
    {
        var model = new ContextBreadcrumbViewModel
        {
            SchemaName = string.Empty
        };

        Assert.AreEqual("No Schemas", model.SchemaDisplayName);
    }

    [TestMethod]
    public void SchemaDisplayName_ReturnsDecodedCanonicalSubset()
    {
        var model = new ContextBreadcrumbViewModel
        {
            SchemaName = "HR,Sales%2CEast"
        };

        Assert.AreEqual("HR,Sales,East", model.SchemaDisplayName);
    }

    [TestMethod]
    public void SchemaDisplayName_ReturnsNoSchemas_ForAccess()
    {
        var model = new ContextBreadcrumbViewModel
        {
            UsesNoSchemaScope = true
        };

        Assert.AreEqual("No Schemas", model.SchemaDisplayName);
    }

    [TestMethod]
    public void ObjectDisplayName_ReturnsSchemaQualifiedName_WhenSchemaPresent()
    {
        var model = new ContextBreadcrumbViewModel
        {
            ObjectSchemaName = "dbo",
            ObjectName = "usp_ProfileTable"
        };

        Assert.AreEqual("dbo.usp_ProfileTable", model.ObjectDisplayName);
    }

    [TestMethod]
    public void ObjectDisplayName_ReturnsObjectName_WhenObjectSchemaIsSelected()
    {
        var model = new ContextBreadcrumbViewModel
        {
            SupportsSchemaScopes = true,
            DatabaseName = "AppDb",
            SchemaName = "dbo,Sales",
            ObjectSchemaName = "sales",
            ObjectName = "Orders"
        };

        Assert.AreEqual("Orders", model.ObjectDisplayName);
    }

    [TestMethod]
    public void ObjectDisplayName_ReturnsObjectName_WhenSchemaMissing()
    {
        var model = new ContextBreadcrumbViewModel
        {
            ObjectName = "Orders"
        };

        Assert.AreEqual("Orders", model.ObjectDisplayName);
    }

    [TestMethod]
    public void HasSchema_IsTrue_ForAccessDatabaseUsingNoSchemaScope()
    {
        var model = new ContextBreadcrumbViewModel
        {
            DatabaseName = "Inventory.accdb",
            UsesNoSchemaScope = true
        };

        Assert.IsTrue(model.HasSchema);
        Assert.AreEqual("No Schemas", model.SchemaDisplayName);
    }

    [TestMethod]
    public void HasProvider_IsTrue_WhenProviderNameSet()
    {
        var model = new ContextBreadcrumbViewModel
        {
            ProviderName = "SQL Server"
        };

        Assert.IsTrue(model.HasProvider);
    }

    [TestMethod]
    public void ServerLabel_DefaultsToServer()
    {
        var model = new ContextBreadcrumbViewModel();

        Assert.AreEqual("Server", model.ServerLabel);
    }
}
