using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using IBM.Data.Db2;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class Db2RelationshipDiscovery
{
    public static async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var connectionString = Db2MetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new DB2Connection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        var relationships = new List<RelationshipModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                r.constname AS constraint_name,
                r.tabschema AS child_schema,
                r.tabname AS child_table,
                ck.colname AS child_column,
                r.reftabschema AS parent_schema,
                r.reftabname AS parent_table,
                pk.colname AS parent_column,
                r.deleterule AS delete_rule,
                r.updaterule AS update_rule,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM syscat.indexcoluse i
                    INNER JOIN syscat.indexes idx
                      ON i.indschema = idx.indschema
                     AND i.indname = idx.indname
                    WHERE idx.tabschema = r.tabschema
                      AND idx.tabname = r.tabname
                      AND i.colname = ck.colname
                ) THEN 1 ELSE 0 END AS is_indexed,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM syscat.indexcoluse i
                    INNER JOIN syscat.indexes idx
                      ON i.indschema = idx.indschema
                     AND i.indname = idx.indname
                    WHERE idx.tabschema = r.tabschema
                      AND idx.tabname = r.tabname
                      AND idx.uniquerule IN ('P', 'U')
                      AND i.colname = ck.colname
                ) THEN 1 ELSE 0 END AS is_unique_child
            FROM syscat.references r
            INNER JOIN syscat.keycoluse ck
                ON ck.constname = r.constname
               AND ck.tabschema = r.tabschema
               AND ck.tabname = r.tabname
            INNER JOIN syscat.keycoluse pk
                ON pk.constname = r.refkeyname
               AND pk.tabschema = r.reftabschema
               AND pk.tabname = r.reftabname
               AND pk.colseq = ck.colseq
            WHERE r.tabschema NOT LIKE 'SYS%'
              AND r.reftabschema NOT LIKE 'SYS%'
            ORDER BY parent_schema, parent_table, parent_column, child_schema, child_table, child_column;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var uniqueChild = ReadBoolean(reader, "is_unique_child");

            relationships.Add(new RelationshipModel
            {
                Type = RelationshipType.Explicit,
                ConstraintName = ReadString(reader, "constraint_name"),
                ChildSchema = ReadString(reader, "child_schema"),
                ChildTable = ReadString(reader, "child_table"),
                ChildColumn = ReadString(reader, "child_column"),
                ParentSchema = ReadString(reader, "parent_schema"),
                ParentTable = ReadString(reader, "parent_table"),
                ParentColumn = ReadString(reader, "parent_column"),
                DeleteAction = MapRule(ReadString(reader, "delete_rule")),
                UpdateAction = MapRule(ReadString(reader, "update_rule")),
                IsEnabled = true,
                IsTrusted = true,
                IsIndexed = ReadBoolean(reader, "is_indexed"),
                Cardinality = uniqueChild ? "One-to-One" : "Many-to-One"
            });
        }

        return new RelationshipBrowserViewModel
        {
            Relationships = relationships
        };
    }

    private static string MapRule(string ruleCode)
    {
        return ruleCode.Trim().ToUpperInvariant() switch
        {
            "A" => "NO ACTION",
            "R" => "RESTRICT",
            "C" => "CASCADE",
            "N" => "SET NULL",
            "D" => "SET DEFAULT",
            _ => string.IsNullOrWhiteSpace(ruleCode) ? "NO ACTION" : ruleCode
        };
    }

    private static string ReadString(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return string.Empty;
        }

        return (Convert.ToString(reader.GetValue(ordinal)) ?? string.Empty).TrimEnd();
    }

    private static bool ReadBoolean(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return false;
        }

        return Convert.ToInt32(reader.GetValue(ordinal)) != 0;
    }
}
