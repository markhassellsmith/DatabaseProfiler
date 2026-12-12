namespace DatabaseProfiler.App.Models;

public sealed class SchemaSelectionViewModel
{
    public IReadOnlyList<string> AvailableSchemas { get; init; } = [];

    public IReadOnlyList<string> SelectedSchemas { get; init; } = [];

    public DatabaseProviderType ProviderType { get; init; } = DatabaseProviderType.SqlServer;

    public string InputName { get; init; } = "SelectedSchemas";

    public string ControlId { get; init; } = "schema-selection";

    public string Title { get; init; } = "Schema / Owner filter";

    public string ApplyButtonText { get; init; } = "Apply schemas";

    public bool ShowApplyButton { get; init; } = true;

    public bool IsReadOnly { get; init; }

    public bool AllowEmptySelection { get; init; }

    public bool ForceExpanded { get; init; }

    public bool SupportsSchemaSelection => DatabaseProviderCapabilities.SupportsObjectSchemas(ProviderType);

    public bool IsVisible => SupportsSchemaSelection && AvailableSchemas.Count > 0;

    public bool IsSelectionValid => AllowEmptySelection || SelectedSchemas.Any(IsAvailableSchema);

    public bool IsSelected(string schemaName)
    {
        return SelectedSchemas.Contains(schemaName, StringComparer.OrdinalIgnoreCase);
    }

    private bool IsAvailableSchema(string schemaName)
    {
        return AvailableSchemas.Contains(schemaName, StringComparer.OrdinalIgnoreCase);
    }
}
