namespace DatabaseProfiler.App.Models;

/// <summary>
/// View model for browsing database constraints.
/// </summary>
public sealed class ConstraintBrowserViewModel
{
    /// <summary>
    /// Server/database name being browsed.
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// Database name being browsed.
    /// </summary>
    public string? DatabaseName { get; set; }

    /// <summary>
    /// All constraints discovered in the database.
    /// </summary>
    public IReadOnlyList<ConstraintModel> Constraints { get; set; } = [];

    /// <summary>
    /// Total count of primary key constraints.
    /// </summary>
    public int PrimaryKeyCount => Constraints.Count(c => c.Type == ConstraintType.PrimaryKey);

    /// <summary>
    /// Total count of foreign key constraints.
    /// </summary>
    public int ForeignKeyCount => Constraints.Count(c => c.Type == ConstraintType.ForeignKey);

    /// <summary>
    /// Total count of unique constraints.
    /// </summary>
    public int UniqueCount => Constraints.Count(c => c.Type == ConstraintType.Unique);

    /// <summary>
    /// Total count of check constraints.
    /// </summary>
    public int CheckCount => Constraints.Count(c => c.Type == ConstraintType.Check);

    /// <summary>
    /// Total count of not null constraints.
    /// </summary>
    public int NotNullCount => Constraints.Count(c => c.Type == ConstraintType.NotNull);

    /// <summary>
    /// Total count of all constraints.
    /// </summary>
    public int TotalCount => Constraints.Count;

    /// <summary>
    /// Count of disabled constraints.
    /// </summary>
    public int DisabledCount => Constraints.Count(c => !c.IsEnabled);
}
