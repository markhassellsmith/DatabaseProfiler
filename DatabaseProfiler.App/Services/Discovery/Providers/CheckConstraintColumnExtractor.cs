using System.Text.RegularExpressions;
using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public static class CheckConstraintColumnExtractor
{
    public static string ExtractColumns(
        string? expression,
        IEnumerable<string> tableColumns,
        DatabaseProviderType providerType)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return "N/A";
        }

        var columns = tableColumns
            .Where(column => !string.IsNullOrWhiteSpace(column))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (columns.Length == 0)
        {
            return "N/A";
        }

        var searchableExpression = NormalizeExpression(expression);
        var referencedColumns = columns
            .Where(column => ContainsIdentifier(searchableExpression, column))
            .OrderBy(column => column, StringComparer.OrdinalIgnoreCase)
            .Select(column => FormatColumnName(column, providerType))
            .ToArray();

        return referencedColumns.Length == 0
            ? "N/A"
            : string.Join(", ", referencedColumns);
    }

    private static string NormalizeExpression(string expression)
    {
        var normalized = expression;

        normalized = Regex.Replace(normalized, @"\[((?:\]\]|[^\]])+)\]", "$1", RegexOptions.CultureInvariant);
        normalized = Regex.Replace(normalized, @"`((?:``|[^`])+)`", "$1", RegexOptions.CultureInvariant);
        normalized = Regex.Replace(normalized, "\"((?:\"\"|[^\"])+)\"", "$1", RegexOptions.CultureInvariant);
        normalized = Regex.Replace(normalized, @"'(?:''|[^'])*'", " ", RegexOptions.CultureInvariant);

        return normalized;
    }

    private static bool ContainsIdentifier(string expression, string columnName)
    {
        var escapedName = Regex.Escape(columnName);
        var pattern = $@"(?<![A-Za-z0-9_$]){escapedName}(?![A-Za-z0-9_$])";
        return Regex.IsMatch(expression, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static string FormatColumnName(string columnName, DatabaseProviderType providerType)
    {
        if (!columnName.Any(char.IsWhiteSpace))
        {
            return columnName;
        }

        return providerType switch
        {
            DatabaseProviderType.SqlServer => $"[{columnName.Replace("]", "]]")}]",
            DatabaseProviderType.MicrosoftAccess => $"[{columnName.Replace("]", "]]")}]",
            DatabaseProviderType.MySql => $"`{columnName.Replace("`", "``")}`",
            DatabaseProviderType.PostgreSql
                or DatabaseProviderType.Oracle
                or DatabaseProviderType.Sqlite
                or DatabaseProviderType.IBMDb2 => $"\"{columnName.Replace("\"", "\"\"")}\"",
            _ => columnName
        };
    }
}
