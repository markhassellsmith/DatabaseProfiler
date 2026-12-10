namespace DatabaseProfiler.App.Models;

/// <summary>
/// Represents a database trigger in a schema.
/// </summary>
public sealed class SchemaTriggerModel
{
    /// <summary>
    /// Gets or sets the trigger name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the schema name. May be empty for schema-less databases (SQLite, Access).
    /// </summary>
    public string SchemaName { get; set; } = string.Empty;

    /// <summary>
    /// Gets the display name combining schema and trigger name.
    /// </summary>
    public string DisplayName => string.IsNullOrWhiteSpace(SchemaName) ? Name : $"{SchemaName}.{Name}";

    /// <summary>
    /// Gets the selection value for use in forms and exports.
    /// </summary>
    public string SelectionValue => string.IsNullOrWhiteSpace(SchemaName) ? Name : $"{SchemaName}|{Name}";

    /// <summary>
    /// Gets or sets the name of the table this trigger applies to.
    /// May be null for database-level or DDL triggers.
    /// </summary>
    public string? TableName { get; set; }

    /// <summary>
    /// Gets or sets the trigger event (INSERT, UPDATE, DELETE, DDL, etc.).
    /// </summary>
    public string? TriggerEvent { get; set; }

    /// <summary>
    /// Gets or sets the trigger timing (BEFORE, AFTER, INSTEAD OF).
    /// </summary>
    public string? TriggerTiming { get; set; }

    /// <summary>
    /// Gets or sets whether this trigger is enabled or disabled.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the full trigger definition/body.
    /// Only populated when explicitly requested.
    /// </summary>
    public string? Definition { get; set; }

    /// <summary>
    /// Gets or sets the trigger creation date.
    /// Optional; not all providers supply this.
    /// </summary>
    public DateTime? CreatedDate { get; set; }

    /// <summary>
    /// Gets or sets the trigger modification date.
    /// Optional; not all providers supply this.
    /// </summary>
    public DateTime? ModifiedDate { get; set; }

    /// <summary>
    /// Gets or sets the trigger level (ROW or STATEMENT).
    /// Optional; only relevant for providers that support both levels.
    /// </summary>
    public string? TriggerLevel { get; set; }

    /// <summary>
    /// Gets or sets the trigger scope.
    /// Values: "Object" (table-level DML), "Database" (database-level DDL), "Server" (server-level DDL).
    /// </summary>
    public string TriggerScope { get; set; } = "Object";
}
