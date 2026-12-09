namespace DatabaseProfiler.App.Models;

public sealed record ErdGraphDto(
    string Provider,
    string Database,
    string SchemaScopeKey,
    IReadOnlyList<ErdNodeDto> Nodes,
    IReadOnlyList<ErdEdgeDto> Edges,
    IReadOnlyList<ErdAnnotationDto> Annotations,
    ErdRenderMetadataDto Metadata);

public sealed record ErdNodeDto(
    string NodeKey,
    string SelectionValue,
    string Schema,
    string Table,
    string DisplayName,
    int ColumnCount,
    long RowCount,
    bool HasPrimaryKey,
    double X,
    double Y,
    bool IsLocked,
    bool IsExpanded,
    IReadOnlyList<string>? PrimaryKeyColumns = null,
    IReadOnlyList<string>? ForeignKeyColumns = null);

public sealed record ErdEdgeDto(
    string EdgeKey,
    string FromNodeKey,
    string ToNodeKey,
    string RelationshipType,
    string Confidence,
    string Cardinality,
    string Label,
    string? ParentColumn = null,
    string? ChildColumn = null);

public sealed record ErdAnnotationDto(
    string AnnotationKey,
    string Text,
    double X,
    double Y,
    string AnchorType,
    string? AnchorKey,
    string? StyleKey);

public sealed record ErdRenderMetadataDto(
    string Theme,
    string LayoutMode,
    string SpacingMode,
    DateTimeOffset GeneratedAtUtc,
    string Version);
