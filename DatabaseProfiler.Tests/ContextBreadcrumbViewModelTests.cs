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
    public void ObjectDisplayName_ReturnsObjectName_WhenSchemaMissing()
    {
        var model = new ContextBreadcrumbViewModel
        {
            ObjectName = "Orders"
        };

        Assert.AreEqual("Orders", model.ObjectDisplayName);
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
