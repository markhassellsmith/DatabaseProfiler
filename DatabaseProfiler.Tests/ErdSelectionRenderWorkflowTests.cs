using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Reporting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ErdSelectionRenderWorkflowTests
{
    [TestMethod]
    public void SelectionWorkflow_SelectedTablesAndToggles_ProducesExpectedRenderableGraph()
    {
        var builder = new ErdDiagramGraphBuilder();
        var tables = new[]
        {
            new SchemaTableModel { SchemaName = "sales", Name = "Customers", ColumnCount = 5, RowCount = 25, HasPrimaryKey = true },
            new SchemaTableModel { SchemaName = "sales", Name = "Orders", ColumnCount = 8, RowCount = 140, HasPrimaryKey = true },
            new SchemaTableModel { SchemaName = "sales", Name = "Invoices", ColumnCount = 6, RowCount = 40, HasPrimaryKey = true }
        };

        var relationships = new[]
        {
            new RelationshipModel
            {
                Type = RelationshipType.Explicit,
                ParentSchema = "sales",
                ParentTable = "Customers",
                ParentColumn = "CustomerId",
                ChildSchema = "sales",
                ChildTable = "Orders",
                ChildColumn = "CustomerId",
                Cardinality = "One-to-Many",
                ConstraintName = "FK_Orders_Customers"
            },
            new RelationshipModel
            {
                Type = RelationshipType.Suggested,
                Confidence = ConfidenceLevel.High,
                ParentSchema = "sales",
                ParentTable = "Customers",
                ParentColumn = "CustomerId",
                ChildSchema = "sales",
                ChildTable = "Invoices",
                ChildColumn = "CustomerId",
                Cardinality = "One-to-Many",
                ConstraintName = ""
            }
        };

        var sourceGraph = builder.BuildGraph(
            DatabaseProviderType.SqlServer,
            "SalesDb",
            tables,
            relationships,
            ["sales"],
            "light",
            DateTimeOffset.UtcNow);

        var selectedTableIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "sales|Customers",
            "sales|Orders"
        };

        var renderGraph = builder.FilterGraph(
            sourceGraph,
            selectedTableIds,
            includeExplicit: true,
            includeSuggested: true);

        Assert.AreEqual(2, renderGraph.Nodes.Count);
        Assert.AreEqual(1, renderGraph.Edges.Count);
        Assert.AreEqual("explicit", renderGraph.Edges[0].RelationshipType);
        Assert.AreEqual("sales|Orders", renderGraph.Edges[0].FromNodeKey);
        Assert.AreEqual("sales|Customers", renderGraph.Edges[0].ToNodeKey);
    }
}
