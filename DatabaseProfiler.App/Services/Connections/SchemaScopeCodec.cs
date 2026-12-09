namespace DatabaseProfiler.App.Services.Connections;

public static class SchemaScopeCodec
{
    private static readonly StringComparer SchemaComparer = StringComparer.OrdinalIgnoreCase;

    public static IReadOnlyList<string> DecodeCsv(string? encodedCsv)
    {
        if (string.IsNullOrWhiteSpace(encodedCsv))
        {
            return Array.Empty<string>();
        }

        var normalized = NormalizeSchemaNames(
            encodedCsv
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(token => Uri.UnescapeDataString(token.Trim())));

        return normalized;
    }

    public static string? EncodeCanonical(IEnumerable<string>? schemaNames)
    {
        if (schemaNames is null)
        {
            return null;
        }

        var normalized = NormalizeSchemaNames(schemaNames);
        if (normalized.Count == 0)
        {
            return null;
        }

        return string.Join(",", normalized.Select(Uri.EscapeDataString));
    }

    public static string? NormalizeEncodedCsv(string? encodedCsv)
    {
        return EncodeCanonical(DecodeCsv(encodedCsv));
    }

    public static IReadOnlyList<string> ResolveSelection(
        IEnumerable<string> submittedSchemas,
        IEnumerable<string> availableSchemaNames,
        string? encodedSessionScope,
        bool selectionWasSubmitted)
    {
        var available = NormalizeSchemaNames(availableSchemaNames);
        if (!selectionWasSubmitted && encodedSessionScope is null)
        {
            return available;
        }

        var candidates = selectionWasSubmitted
            ? submittedSchemas
            : DecodeCsv(encodedSessionScope);
        var availableSet = new HashSet<string>(available, SchemaComparer);
        return NormalizeSchemaNames(candidates.Where(availableSet.Contains));
    }

    public static bool RepresentsAllSchemas(string? encodedSelectedScope, IEnumerable<string>? availableSchemaNames)
    {
        var selected = DecodeCsv(encodedSelectedScope);
        var available = NormalizeSchemaNames(availableSchemaNames ?? Array.Empty<string>());

        if (available.Count == 0)
        {
            return encodedSelectedScope is null;
        }

        if (selected.Count != available.Count)
        {
            return false;
        }

        var selectedSet = new HashSet<string>(selected, SchemaComparer);
        return available.All(selectedSet.Contains);
    }

    public static string ToDisplayCsv(string? encodedSelectedScope)
    {
        return string.Join(",", DecodeCsv(encodedSelectedScope));
    }

    private static List<string> NormalizeSchemaNames(IEnumerable<string> schemaNames)
    {
        return schemaNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(SchemaComparer)
            .OrderBy(name => name, SchemaComparer)
            .ToList();
    }
}
