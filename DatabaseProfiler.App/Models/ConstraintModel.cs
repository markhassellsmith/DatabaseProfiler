namespace DatabaseProfiler.App.Models;

/// <summary>
/// Type of database constraint.
/// </summary>
public enum ConstraintType
{
    /// <summary>
    /// Primary key constraint.
    /// </summary>
    PrimaryKey,

    /// <summary>
    /// Foreign key constraint.
    /// </summary>
    ForeignKey,

    /// <summary>
    /// Unique constraint.
    /// </summary>
    Unique,

    /// <summary>
    /// Check constraint.
    /// </summary>
    Check,

    /// <summary>
    /// Not null constraint.
    /// </summary>
    NotNull
}

/// <summary>
/// Represents a database constraint on a table or column.
/// </summary>
public sealed class ConstraintModel
{
    /// <summary>
    /// Type of constraint.
    /// </summary>
    public required ConstraintType Type { get; init; }

    /// <summary>
    /// Name of the constraint.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Schema name where the constraint is defined.
    /// </summary>
    public required string SchemaName { get; init; }

    /// <summary>
    /// Table name where the constraint is defined.
    /// </summary>
    public required string TableName { get; init; }

    /// <summary>
    /// Column name(s) affected by the constraint (comma-separated for multi-column).
    /// </summary>
    public required string Columns { get; init; }

    /// <summary>
    /// For foreign keys: referenced schema.
    /// </summary>
    public string? ReferencedSchema { get; init; }

    /// <summary>
    /// For foreign keys: referenced table.
    /// </summary>
    public string? ReferencedTable { get; init; }

    /// <summary>
    /// For foreign keys: referenced column(s).
    /// </summary>
    public string? ReferencedColumns { get; init; }

    /// <summary>
    /// For check constraints: the check condition/predicate.
    /// </summary>
    public string? CheckCondition { get; init; }

    /// <summary>
    /// Whether the constraint is enabled.
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// Whether the constraint has been validated (for FKs).
    /// </summary>
    public bool IsValidated { get; init; }

    /// <summary>
    /// For FKs: delete referential action.
    /// </summary>
    public string? DeleteAction { get; init; }

    /// <summary>
    /// Display text for constraint type.
    /// </summary>
    public string TypeDisplay => Type switch
    {
        ConstraintType.PrimaryKey => "PRIMARY KEY",
        ConstraintType.ForeignKey => "FOREIGN KEY",
        ConstraintType.Unique => "UNIQUE",
        ConstraintType.Check => "CHECK",
        ConstraintType.NotNull => "NOT NULL",
        _ => "UNKNOWN"
    };

    /// <summary>
    /// Fully qualified table name for display.
    /// </summary>
    public string TableDisplay => string.IsNullOrWhiteSpace(SchemaName)
        ? TableName
        : $"{SchemaName}.{TableName}";

    /// <summary>
    /// Display text for referenced table (FK only).
    /// </summary>
    public string? ReferencedTableDisplay => string.IsNullOrWhiteSpace(ReferencedSchema)
        ? ReferencedTable
        : string.IsNullOrWhiteSpace(ReferencedTable)
            ? null
            : $"{ReferencedSchema}.{ReferencedTable}";

    /// <summary>
    /// Complete constraint description for display.
    /// </summary>
    public int KeyColumnCount
    {
        get
        {
            if (Type is not (ConstraintType.PrimaryKey or ConstraintType.ForeignKey or ConstraintType.Unique)
                || string.IsNullOrWhiteSpace(Columns)
                || Columns.Equals("N/A", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            return Columns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
        }
    }

    public bool IsCompositeKey => KeyColumnCount > 1;

    public string KeyShapeDisplay => KeyColumnCount switch
    {
        0 => "Unknown",
        1 => "Single column",
        _ => $"Composite ({KeyColumnCount} columns)"
    };

    public string ConstraintDisplay => Type switch
    {
        ConstraintType.PrimaryKey => $"PK: {Columns}",
        ConstraintType.ForeignKey => $"FK: {Columns} → {ReferencedTableDisplay}({ReferencedColumns})",
        ConstraintType.Unique => $"UNIQUE: {Columns}",
        ConstraintType.Check => $"CHECK: {CheckCondition}",
        ConstraintType.NotNull => $"NOT NULL: {Columns}",
        _ => $"{TypeDisplay}: {Columns}"
    };
}
