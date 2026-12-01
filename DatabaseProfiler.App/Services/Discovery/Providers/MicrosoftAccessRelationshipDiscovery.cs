using System.Data;
using System.Data.OleDb;
using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MicrosoftAccessRelationshipDiscovery
{
    public static RelationshipBrowserViewModel DiscoverRelationships(OleDbConnection connection)
    {
        var relationships = new List<RelationshipModel>();

        DataTable foreignKeys;
        try
        {
            foreignKeys = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Foreign_Keys, null)
                ?? new DataTable();
        }
        catch (OleDbException)
        {
            return new RelationshipBrowserViewModel { Relationships = relationships };
        }

        foreach (DataRow row in foreignKeys.Rows)
        {
            var parentTable = GetString(row, "PK_TABLE_NAME") ?? GetString(row, "PK_TABLE_NAME ");
            var parentColumn = GetString(row, "PK_COLUMN_NAME");
            var childTable = GetString(row, "FK_TABLE_NAME");
            var childColumn = GetString(row, "FK_COLUMN_NAME");

            if (string.IsNullOrWhiteSpace(parentTable)
                || string.IsNullOrWhiteSpace(parentColumn)
                || string.IsNullOrWhiteSpace(childTable)
                || string.IsNullOrWhiteSpace(childColumn))
            {
                continue;
            }

            var constraintName = GetString(row, "FK_NAME")
                ?? GetString(row, "CONSTRAINT_NAME")
                ?? GetString(row, "FK_TABLE_NAME") ?? string.Empty;
            var childPrimaryKeyColumns = LoadPrimaryKeyColumns(connection, childTable);
            var isUniqueChild = childPrimaryKeyColumns.Contains(childColumn);
            var isIndexed = LoadIndexedColumns(connection, childTable).Contains(childColumn);

            relationships.Add(new RelationshipModel
            {
                Type = RelationshipType.Explicit,
                Confidence = ConfidenceLevel.NotApplicable,
                ConstraintName = string.IsNullOrWhiteSpace(constraintName) ? null : constraintName,
                ParentSchema = string.Empty,
                ParentTable = parentTable,
                ParentColumn = parentColumn,
                ChildSchema = string.Empty,
                ChildTable = childTable,
                ChildColumn = childColumn,
                DeleteAction = MapRule(GetString(row, "DELETE_RULE")),
                UpdateAction = MapRule(GetString(row, "UPDATE_RULE")),
                IsEnabled = true,
                IsTrusted = true,
                IsIndexed = isIndexed,
                Cardinality = isUniqueChild ? "One-to-One" : "Many-to-One"
            });
        }

        return new RelationshipBrowserViewModel
        {
            Relationships = relationships
                .GroupBy(r => $"{r.ConstraintName}|{r.ParentTable}|{r.ParentColumn}|{r.ChildTable}|{r.ChildColumn}", StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(r => r.ParentTable, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.ParentColumn, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.ChildTable, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.ChildColumn, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    private static HashSet<string> LoadPrimaryKeyColumns(OleDbConnection connection, string tableName)
    {
        try
        {
            var table = connection.GetOleDbSchemaTable(
                OleDbSchemaGuid.Primary_Keys,
                [null, null, tableName]) ?? new DataTable();

            return table.Rows.Cast<DataRow>()
                .Select(row => GetString(row, "COLUMN_NAME"))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (OleDbException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static HashSet<string> LoadIndexedColumns(OleDbConnection connection, string tableName)
    {
        try
        {
            var table = connection.GetOleDbSchemaTable(
                OleDbSchemaGuid.Indexes,
                [null, null, null, null, tableName]) ?? new DataTable();

            return table.Rows.Cast<DataRow>()
                .Select(row => GetString(row, "COLUMN_NAME"))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (OleDbException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string MapRule(string? ruleValue)
    {
        if (string.IsNullOrWhiteSpace(ruleValue))
        {
            return "NO ACTION";
        }

        if (int.TryParse(ruleValue, out var numericRule))
        {
            return numericRule switch
            {
                1 => "CASCADE",
                2 => "SET NULL",
                3 => "SET DEFAULT",
                4 => "NO ACTION",
                0 => "NO ACTION",
                _ => "NO ACTION"
            };
        }

        return ruleValue.Trim().ToUpperInvariant() switch
        {
            "CASCADE" => "CASCADE",
            "SET NULL" => "SET NULL",
            "SET DEFAULT" => "SET DEFAULT",
            "NO ACTION" => "NO ACTION",
            "RESTRICT" => "RESTRICT",
            _ => "NO ACTION"
        };
    }

    private static string? GetString(DataRow row, string columnName)
    {
        var actualColumnName = row.Table.Columns
            .Cast<DataColumn>()
            .FirstOrDefault(column => string.Equals(column.ColumnName, columnName, StringComparison.OrdinalIgnoreCase))
            ?.ColumnName;

        if (actualColumnName is null || row[actualColumnName] == DBNull.Value)
        {
            return null;
        }

        var value = Convert.ToString(row[actualColumnName])?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

}
