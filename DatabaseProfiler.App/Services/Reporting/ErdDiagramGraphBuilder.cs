using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Reporting;

public sealed class ErdDiagramGraphBuilder
{
    public ErdGraphDto BuildGraph(
        DatabaseProviderType providerType,
        string database,
        IReadOnlyList<SchemaTableModel> availableTables,
        IReadOnlyList<RelationshipModel> relationships,
        IReadOnlyList<string> selectedSchemas,
        string theme,
        DateTimeOffset generatedAtUtc,
        IReadOnlyDictionary<string, IReadOnlyList<SchemaColumnModel>>? columnsByTable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(database);
        ArgumentNullException.ThrowIfNull(availableTables);
        ArgumentNullException.ThrowIfNull(relationships);
        ArgumentNullException.ThrowIfNull(selectedSchemas);
        ArgumentException.ThrowIfNullOrWhiteSpace(theme);

        var schemaScopeKey = BuildSchemaScopeKey(selectedSchemas);
        var tableKeySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var nodes = availableTables
            .Select(table =>
            {
                var nodeKey = BuildSelectionValue(table.SchemaName, table.Name);
                tableKeySet.Add(nodeKey);

                return new ErdNodeDto(
                    NodeKey: nodeKey,
                    SelectionValue: table.SelectionValue,
                    Schema: table.SchemaName,
                    Table: table.Name,
                    DisplayName: table.DisplayName,
                    ColumnCount: table.ColumnCount,
                    RowCount: table.RowCount,
                    HasPrimaryKey: table.HasPrimaryKey,
                    X: 0,
                    Y: 0,
                    IsLocked: false,
                    IsExpanded: false,
                    PrimaryKeyColumns: GetPrimaryKeyColumns(nodeKey, columnsByTable),
                    ForeignKeyColumns: GetForeignKeyColumns(nodeKey, relationships));
            })
            .ToArray();

        var edges = relationships
            .Where(item => tableKeySet.Contains(BuildSelectionValue(item.ParentSchema, item.ParentTable))
                           && tableKeySet.Contains(BuildSelectionValue(item.ChildSchema, item.ChildTable)))
            .Select(item => new ErdEdgeDto(
                EdgeKey: $"{BuildSelectionValue(item.ChildSchema, item.ChildTable)}->{BuildSelectionValue(item.ParentSchema, item.ParentTable)}:{item.ConstraintName}:{item.ParentColumn}:{item.ChildColumn}",
                FromNodeKey: BuildSelectionValue(item.ChildSchema, item.ChildTable),
                ToNodeKey: BuildSelectionValue(item.ParentSchema, item.ParentTable),
                RelationshipType: item.Type == RelationshipType.Explicit ? "explicit" : "suggested",
                Confidence: item.ConfidenceDisplay,
                Cardinality: item.Cardinality,
                Label: string.IsNullOrWhiteSpace(item.ConstraintName)
                    ? $"{item.ChildColumn} -> {item.ParentColumn}"
                    : item.ConstraintName,
                ParentColumn: item.ParentColumn,
                ChildColumn: item.ChildColumn)
)
            .ToArray();

        return new ErdGraphDto(
            Provider: providerType.ToString(),
            Database: database,
            SchemaScopeKey: schemaScopeKey,
            Nodes: nodes,
            Edges: edges,
            Annotations: [],
            Metadata: new ErdRenderMetadataDto(
                Theme: theme,
                LayoutMode: "auto",
                SpacingMode: "normal",
                GeneratedAtUtc: generatedAtUtc,
                Version: "1"));
    }

    public ErdGraphDto BuildEmptyGraph(
        string database,
        IReadOnlyList<string> selectedSchemas,
        string theme,
        DateTimeOffset generatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(selectedSchemas);
        ArgumentException.ThrowIfNullOrWhiteSpace(theme);

        return new ErdGraphDto(
            Provider: string.Empty,
            Database: database,
            SchemaScopeKey: BuildSchemaScopeKey(selectedSchemas),
            Nodes: [],
            Edges: [],
            Annotations: [],
            Metadata: new ErdRenderMetadataDto(
                Theme: theme,
                LayoutMode: "auto",
                SpacingMode: "normal",
                GeneratedAtUtc: generatedAtUtc,
                Version: "1"));
    }

    public ErdGraphDto FilterGraph(
        ErdGraphDto graph,
        ISet<string> selectedTableIds,
        bool includeExplicit,
        bool includeSuggested)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(selectedTableIds);

        var selectedNodes = graph.Nodes
            .Where(node => selectedTableIds.Contains(node.SelectionValue))
            .ToArray();

        var selectedNodeKeys = new HashSet<string>(selectedNodes.Select(node => node.NodeKey), StringComparer.OrdinalIgnoreCase);

        var selectedEdges = graph.Edges
            .Where(edge => selectedNodeKeys.Contains(edge.FromNodeKey)
                           && selectedNodeKeys.Contains(edge.ToNodeKey)
                           && ((includeExplicit && edge.RelationshipType.Equals("explicit", StringComparison.OrdinalIgnoreCase))
                               || (includeSuggested && edge.RelationshipType.Equals("suggested", StringComparison.OrdinalIgnoreCase))))
            .ToArray();

        return graph with
        {
            Nodes = selectedNodes,
            Edges = selectedEdges
        };
    }

    private static IReadOnlyList<string> GetPrimaryKeyColumns(
        string nodeKey,
        IReadOnlyDictionary<string, IReadOnlyList<SchemaColumnModel>>? columnsByTable)
    {
        if (columnsByTable is null
            || !columnsByTable.TryGetValue(nodeKey, out var columns)
            || columns is null)
        {
            return [];
        }

        return columns
            .Where(column => column.IsPrimaryKey)
            .Select(column => column.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> GetForeignKeyColumns(
        string nodeKey,
        IReadOnlyList<RelationshipModel> relationships)
    {
        return relationships
            .SelectMany(relationship =>
            {
                var childKey = BuildSelectionValue(relationship.ChildSchema, relationship.ChildTable);

                if (nodeKey.Equals(childKey, StringComparison.OrdinalIgnoreCase))
                {
                    return new[] { relationship.ChildColumn };
                }

                return Array.Empty<string>();
            })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string BuildSchemaScopeKey(IReadOnlyList<string> selectedSchemas)
    {
        if (selectedSchemas.Count == 0)
        {
            return "all";
        }

        return string.Join(",", selectedSchemas.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));
    }

    private static string BuildSelectionValue(string? schemaName, string tableName)
    {
        return string.IsNullOrWhiteSpace(schemaName)
            ? tableName
            : $"{schemaName}|{tableName}";
    }
}
