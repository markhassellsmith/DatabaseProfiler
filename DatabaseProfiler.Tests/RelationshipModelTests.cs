using DatabaseProfiler.App.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class RelationshipModelTests
{
    [TestMethod]
    public void ParentAndChildDisplay_OmitLeadingPeriod_WhenSchemaIsEmpty()
    {
        var model = new RelationshipModel
        {
            Type = RelationshipType.Explicit,
            Confidence = ConfidenceLevel.NotApplicable,
            ConstraintName = "FK_Test",
            ParentSchema = string.Empty,
            ParentTable = "Customers",
            ParentColumn = "CustomerID",
            ChildSchema = string.Empty,
            ChildTable = "Orders",
            ChildColumn = "CustomerID",
            DeleteAction = "NO ACTION",
            UpdateAction = "NO ACTION",
            IsEnabled = true,
            IsTrusted = true,
            IsIndexed = true,
            Cardinality = "Many-to-One"
        };

        Assert.AreEqual("Customers", model.ParentTableDisplay);
        Assert.AreEqual("Orders", model.ChildTableDisplay);
        Assert.AreEqual("Orders.CustomerID → Customers.CustomerID", model.RelationshipDisplay);
    }

    [TestMethod]
    public void ParentAndChildDisplay_IncludeSchema_WhenSchemaIsPresent()
    {
        var model = new RelationshipModel
        {
            Type = RelationshipType.Explicit,
            Confidence = ConfidenceLevel.NotApplicable,
            ConstraintName = "FK_Test",
            ParentSchema = "dbo",
            ParentTable = "Customers",
            ParentColumn = "CustomerID",
            ChildSchema = "sales",
            ChildTable = "Orders",
            ChildColumn = "CustomerID",
            DeleteAction = "NO ACTION",
            UpdateAction = "NO ACTION",
            IsEnabled = true,
            IsTrusted = true,
            IsIndexed = true,
            Cardinality = "Many-to-One"
        };

        Assert.AreEqual("dbo.Customers", model.ParentTableDisplay);
        Assert.AreEqual("sales.Orders", model.ChildTableDisplay);
    }
}
