using System.Text.RegularExpressions;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static partial class MicrosoftAccessObjectSummaryService
{
    public static string CreateSummary(string definition, string filePath, string objectKind, string objectName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);

        var recordSource = GetFirstPropertyValue(definition, "RecordSource");
        var filter = GetFirstPropertyValue(definition, "Filter");
        var orderBy = GetFirstPropertyValue(definition, "OrderBy");
        var filterOn = ParseAccessBoolean(GetFirstPropertyValue(definition, "FilterOn"));
        var allowAdditions = GetTriStateProperty(definition, "AllowAdditions");
        var allowDeletions = GetTriStateProperty(definition, "AllowDeletions");
        var allowEdits = GetTriStateProperty(definition, "AllowEdits");
        var controlSources = GetPropertyValues(definition, "ControlSource")
            .Where(IsBoundField)
            .Select(NormalizeBoundField)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var lines = new List<string>
        {
            $"-- Microsoft Access {objectKind} Summary",
            $"-- Name: {objectName}",
            string.Empty,
            "Record source:",
            $"  {DisplayValue(recordSource)}"
        };

        if (!string.IsNullOrWhiteSpace(recordSource) && !LooksLikeSql(recordSource))
        {
            var recordSourceSql = MicrosoftAccessDaoCatalog.GetQuerySql(filePath, recordSource);
            if (!string.IsNullOrWhiteSpace(recordSourceSql))
            {
                lines.Add("Record source SQL:");
                lines.AddRange(recordSourceSql.Trim().Split(["\r\n", "\n"], StringSplitOptions.None).Select(line => $"  {line}"));
            }
        }

        lines.Add(string.Empty);
        lines.Add($"Bound fields ({controlSources.Length}):");
        if (controlSources.Length == 0)
        {
            lines.Add("  None found");
        }
        else
        {
            lines.AddRange(controlSources.Select(field => $"  - {field}"));
        }

        lines.Add(string.Empty);
        lines.Add("Filters and ordering:");
        lines.Add($"  Filter active: {DisplayBoolean(filterOn)}");
        lines.Add($"  Filter: {DisplayValue(filter)}");
        lines.Add($"  Order by: {DisplayValue(orderBy)}");

        if (objectKind.Equals("Form", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(string.Empty);
            lines.Add("CRUD behavior:");
            lines.Add($"  Create: {DisplayBoolean(allowAdditions)}");
            lines.Add("  Read: Yes");
            lines.Add($"  Update: {DisplayBoolean(allowEdits)}");
            lines.Add($"  Delete: {DisplayBoolean(allowDeletions)}");
            lines.Add("  Note: Macro/VBA-driven actions may add behavior not represented by these form properties.");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static bool IsBoundField(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length > 0
               && !trimmed.StartsWith('=')
               && !trimmed.Contains('(', StringComparison.Ordinal)
               && (!trimmed.StartsWith("[", StringComparison.Ordinal)
                   || (trimmed.EndsWith(']') && trimmed.IndexOf('[', 1) < 0));
    }

    private static string NormalizeBoundField(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length >= 2 && trimmed.StartsWith('[') && trimmed.EndsWith(']')
            ? trimmed[1..^1]
            : trimmed;
    }

    private static bool LooksLikeSql(string value)
    {
        return value.TrimStart().StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
               || value.TrimStart().StartsWith("INSERT ", StringComparison.OrdinalIgnoreCase)
               || value.TrimStart().StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase)
               || value.TrimStart().StartsWith("DELETE ", StringComparison.OrdinalIgnoreCase);
    }

    private static string DisplayValue(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "None" : value.Trim();
    }

    private static string DisplayBoolean(bool? value)
    {
        return value switch
        {
            true => "Yes",
            false => "No",
            _ => "Unknown"
        };
    }

    private static bool? GetTriStateProperty(string definition, string propertyName)
    {
        return ParseAccessBoolean(GetFirstPropertyValue(definition, propertyName));
    }

    private static bool? ParseAccessBoolean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().Trim('"').ToUpperInvariant();
        return normalized switch
        {
            "TRUE" or "YES" or "-1" or "NOTDEFAULT" => true,
            "FALSE" or "NO" or "0" => false,
            _ => int.TryParse(normalized, out var number) ? number != 0 : null
        };
    }

    private static string? GetFirstPropertyValue(string definition, string propertyName)
    {
        return GetPropertyValues(definition, propertyName).FirstOrDefault();
    }

    private static IReadOnlyList<string> GetPropertyValues(string definition, string propertyName)
    {
        return PropertyLineRegex(propertyName).Matches(definition)
            .Select(match => UnescapeAccessValue(match.Groups["value"].Value))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
    }

    private static string UnescapeAccessValue(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1];
        }

        return trimmed.Replace("\"\"", "\"", StringComparison.Ordinal);
    }

    private static Regex PropertyLineRegex(string propertyName)
    {
        return new Regex(
            $"^\\s*{Regex.Escape(propertyName)}\\s*=\\s*(?<value>.*?)(?:\\r?$)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
    }
}
