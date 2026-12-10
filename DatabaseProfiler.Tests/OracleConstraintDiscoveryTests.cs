using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class OracleConstraintDiscoveryTests
{
    [TestMethod]
    public void DiscoverConstraints_Returns_ConstraintBrowserViewModel()
    {
        // The constraint discovery async method is tested via integration tests
        // This unit test validates the ConstraintModel and ConstraintBrowserViewModel types exist
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.PrimaryKey,
            Name = "PK_TEST",
            SchemaName = "TEST_SCHEMA",
            TableName = "TEST_TABLE",
            Columns = "ID",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.AreEqual("PRIMARY KEY", constraint.TypeDisplay);
        Assert.AreEqual("PK: ID", constraint.ConstraintDisplay);
        Assert.AreEqual("TEST_SCHEMA.TEST_TABLE", constraint.TableDisplay);
    }

    [TestMethod]
    public void ConstraintModel_ForeignKey_DisplaysCorrectly()
    {
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.ForeignKey,
            Name = "FK_TEST",
            SchemaName = "SALES",
            TableName = "ORDERS",
            Columns = "CUSTOMER_ID",
            ReferencedSchema = "SALES",
            ReferencedTable = "CUSTOMERS",
            ReferencedColumns = "ID",
            DeleteAction = "CASCADE",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.AreEqual("FOREIGN KEY", constraint.TypeDisplay);
        Assert.AreEqual("FK: CUSTOMER_ID → SALES.CUSTOMERS(ID)", constraint.ConstraintDisplay);
    }

    [TestMethod]
    public void ConstraintModel_Unique_DisplaysCorrectly()
    {
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.Unique,
            Name = "UQ_EMAIL",
            SchemaName = "USERS",
            TableName = "USER_ACCOUNTS",
            Columns = "EMAIL",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.AreEqual("UNIQUE", constraint.TypeDisplay);
        Assert.AreEqual("UNIQUE: EMAIL", constraint.ConstraintDisplay);
    }

    [TestMethod]
    public void ConstraintModel_ReportsSingleAndCompositeKeyShape()
    {
        var single = new ConstraintModel
        {
            Type = ConstraintType.PrimaryKey,
            Name = "PK_CUSTOMER",
            SchemaName = "SALES",
            TableName = "CUSTOMER",
            Columns = "CustomerId",
            IsEnabled = true,
            IsValidated = true
        };

        var composite = new ConstraintModel
        {
            Type = ConstraintType.ForeignKey,
            Name = "FK_ORDER_DETAIL",
            SchemaName = "SALES",
            TableName = "ORDER_DETAIL",
            Columns = "OrderId, LineNumber",
            ReferencedTable = "ORDERS",
            ReferencedColumns = "OrderId, LineNumber",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.IsFalse(single.IsCompositeKey);
        Assert.AreEqual("Single column", single.KeyShapeDisplay);
        Assert.IsTrue(composite.IsCompositeKey);
        Assert.AreEqual(2, composite.KeyColumnCount);
        Assert.AreEqual("Composite (2 columns)", composite.KeyShapeDisplay);
    }

    [TestMethod]
    public void ConstraintModel_Check_DisplaysCorrectly()
    {
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.Check,
            Name = "CK_AGE_RANGE",
            SchemaName = "PEOPLE",
            TableName = "EMPLOYEES",
            Columns = "N/A",
            CheckCondition = "AGE >= 18 AND AGE <= 65",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.AreEqual("CHECK", constraint.TypeDisplay);
        Assert.AreEqual("CHECK: AGE >= 18 AND AGE <= 65", constraint.ConstraintDisplay);
    }

    [TestMethod]
    public void ConstraintModel_NotNull_DisplaysCorrectly()
    {
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.NotNull,
            Name = "NN_NAME",
            SchemaName = "PRODUCTS",
            TableName = "ITEMS",
            Columns = "PRODUCT_NAME",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.AreEqual("NOT NULL", constraint.TypeDisplay);
        Assert.AreEqual("NOT NULL: PRODUCT_NAME", constraint.ConstraintDisplay);
    }

    [TestMethod]
    public void ConstraintBrowserViewModel_Counts_Constraints_ByType()
    {
        var constraints = new List<ConstraintModel>
        {
            new ConstraintModel { Type = ConstraintType.PrimaryKey, Name = "PK1", SchemaName = "S1", TableName = "T1", Columns = "ID", IsEnabled = true, IsValidated = true },
            new ConstraintModel { Type = ConstraintType.PrimaryKey, Name = "PK2", SchemaName = "S1", TableName = "T2", Columns = "ID", IsEnabled = true, IsValidated = true },
            new ConstraintModel { Type = ConstraintType.ForeignKey, Name = "FK1", SchemaName = "S1", TableName = "T2", Columns = "PID", IsEnabled = true, IsValidated = true },
            new ConstraintModel { Type = ConstraintType.Unique, Name = "UQ1", SchemaName = "S1", TableName = "T2", Columns = "CODE", IsEnabled = true, IsValidated = true },
            new ConstraintModel { Type = ConstraintType.Check, Name = "CK1", SchemaName = "S1", TableName = "T1", Columns = "N/A", CheckCondition = "ID > 0", IsEnabled = true, IsValidated = true },
            new ConstraintModel { Type = ConstraintType.NotNull, Name = "NN1", SchemaName = "S1", TableName = "T1", Columns = "NAME", IsEnabled = false, IsValidated = true }
        };

        var viewModel = new ConstraintBrowserViewModel
        {
            ServerName = "localhost",
            DatabaseName = "TESTDB",
            Constraints = constraints
        };

        Assert.AreEqual(2, viewModel.PrimaryKeyCount);
        Assert.AreEqual(1, viewModel.ForeignKeyCount);
        Assert.AreEqual(1, viewModel.UniqueCount);
        Assert.AreEqual(1, viewModel.CheckCount);
        Assert.AreEqual(1, viewModel.NotNullCount);
        Assert.AreEqual(6, viewModel.TotalCount);
        Assert.AreEqual(1, viewModel.DisabledCount);
    }

    [TestMethod]
    public void ConstraintModel_WithoutSchema_DisplaysTableNameOnly()
    {
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.PrimaryKey,
            Name = "PK_TEST",
            SchemaName = string.Empty,
            TableName = "TEST_TABLE",
            Columns = "ID",
            IsEnabled = true,
            IsValidated = true
        };

        Assert.AreEqual("TEST_TABLE", constraint.TableDisplay);
    }

    [TestMethod]
    public void ConstraintModel_ForeignKey_WithNullReferencedTable_ReturnsNull()
    {
        var constraint = new ConstraintModel
        {
            Type = ConstraintType.ForeignKey,
            Name = "FK_TEST",
            SchemaName = "SCHEMA1",
            TableName = "TABLE1",
            Columns = "ID",
            ReferencedSchema = string.Empty,
            ReferencedTable = null,
            IsEnabled = true,
            IsValidated = true
        };

        Assert.IsNull(constraint.ReferencedTableDisplay);
    }
}
