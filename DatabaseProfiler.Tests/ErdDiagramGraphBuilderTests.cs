using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Reporting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ErdDiagramGraphBuilderTests
{
    [TestMethod]
    public void BuildGraph_MapsNodesAndFiltersEdgesToAvailableTables()
    {
        var builder = new ErdDiagramGraphBuilder();
        var tables = new[]
        {
            new SchemaTableModel { SchemaName = "dbo", Name = "Customers", ColumnCount = 5, RowCount = 25, HasPrimaryKey = true },
            new SchemaTableModel { SchemaName = "dbo", Name = "Orders", ColumnCount = 8, RowCount = 140, HasPrimaryKey = true }
        };

        var relationships = new[]
        {
            new RelationshipModel
            {
                Type = RelationshipType.Explicit,
                ParentSchema = "dbo",
                ParentTable = "Customers",
                ParentColumn = "CustomerId",
                ChildSchema = "dbo",
                ChildTable = "Orders",
                ChildColumn = "CustomerId",
                Cardinality = "One-to-Many",
                ConstraintName = "FK_Orders_Customers"
            },
            new RelationshipModel
            {
                Type = RelationshipType.Suggested,
                Confidence = ConfidenceLevel.High,
                ParentSchema = "dbo",
                ParentTable = "Products",
                ParentColumn = "ProductId",
                ChildSchema = "dbo",
                ChildTable = "Orders",
                ChildColumn = "ProductId",
                Cardinality = "One-to-Many",
                ConstraintName = ""
            }
        };

        var graph = builder.BuildGraph(
            DatabaseProviderType.SqlServer,
            "SalesDb",
            tables,
            relationships,
            ["dbo"],
            "dark",
            DateTimeOffset.UtcNow);

        Assert.AreEqual(2, graph.Nodes.Count);
        Assert.AreEqual(1, graph.Edges.Count);
        Assert.AreEqual("explicit", graph.Edges[0].RelationshipType);
        Assert.AreEqual("dbo|Orders", graph.Edges[0].FromNodeKey);
        Assert.AreEqual("dbo|Customers", graph.Edges[0].ToNodeKey);
        Assert.AreEqual("CustomerId", graph.Edges[0].ParentColumn);
        Assert.AreEqual("CustomerId", graph.Edges[0].ChildColumn);
        Assert.AreEqual(0, graph.Nodes[0].ForeignKeyColumns?.Count ?? 0);
        Assert.AreEqual("CustomerId", graph.Nodes[1].ForeignKeyColumns?[0]);
    }

    [TestMethod]
    public void FilterGraph_AppliesSelectionAndRelationshipTypeFlags()
    {
        var builder = new ErdDiagramGraphBuilder();

        var graph = new ErdGraphDto(
            Provider: "SqlServer",
            Database: "SalesDb",
            SchemaScopeKey: "dbo",
            Nodes:
            [
                new ErdNodeDto("dbo|Customers", "dbo|Customers", "dbo", "Customers", "dbo.Customers", 5, 25, true, 0, 0, false, false),
                new ErdNodeDto("dbo|Orders", "dbo|Orders", "dbo", "Orders", "dbo.Orders", 8, 140, true, 0, 0, false, false),
                new ErdNodeDto("dbo|Invoices", "dbo|Invoices", "dbo", "Invoices", "dbo.Invoices", 6, 40, true, 0, 0, false, false)
            ],
            Edges:
            [
                new ErdEdgeDto("e1", "dbo|Orders", "dbo|Customers", "explicit", "", "One-to-Many", "FK_Orders_Customers"),
                new ErdEdgeDto("e2", "dbo|Invoices", "dbo|Customers", "suggested", "High", "One-to-Many", "Invoice->Customer")
            ],
            Annotations: [],
            Metadata: new ErdRenderMetadataDto("dark", "auto", "normal", DateTimeOffset.UtcNow, "1"));

        var selectedAll = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dbo|Customers",
            "dbo|Orders",
            "dbo|Invoices"
        };

        var explicitOnly = builder.FilterGraph(graph, selectedAll, includeExplicit: true, includeSuggested: false);
        Assert.AreEqual(3, explicitOnly.Nodes.Count);
        Assert.AreEqual(1, explicitOnly.Edges.Count);
        Assert.AreEqual("explicit", explicitOnly.Edges[0].RelationshipType);

        var selectedSubset = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dbo|Customers",
            "dbo|Orders"
        };

        var subsetResult = builder.FilterGraph(graph, selectedSubset, includeExplicit: true, includeSuggested: true);
        Assert.AreEqual(2, subsetResult.Nodes.Count);
        Assert.AreEqual(1, subsetResult.Edges.Count);
        Assert.AreEqual("e1", subsetResult.Edges[0].EdgeKey);
    }
}
