using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Oracle.ManagedDataAccess.Client;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class OracleRelationshipDiscovery
{
    public static async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var connectionString = OracleMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new OracleConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        var relationships = await LoadExplicitRelationshipsAsync(sqlConnection, cancellationToken);

        return new RelationshipBrowserViewModel
        {
            Relationships = relationships
        };
    }

    private static async Task<List<RelationshipModel>> LoadExplicitRelationshipsAsync(
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var relationships = new List<RelationshipModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                fk.constraint_name,
                fk.owner AS child_schema,
                fk.table_name AS child_table,
                fk_cols.column_name AS child_column,
                pk.owner AS parent_schema,
                pk.table_name AS parent_table,
                pk_cols.column_name AS parent_column,
                fk.delete_rule,
                fk.status,
                fk.validated,
                CASE WHEN idx.column_name IS NULL THEN 0 ELSE 1 END AS is_indexed,
                CASE WHEN uq.column_name IS NULL THEN 0 ELSE 1 END AS is_unique_child_column
            FROM all_constraints fk
            INNER JOIN all_constraints pk
                ON pk.owner = fk.r_owner
               AND pk.constraint_name = fk.r_constraint_name
            INNER JOIN all_cons_columns fk_cols
                ON fk_cols.owner = fk.owner
               AND fk_cols.constraint_name = fk.constraint_name
               AND fk_cols.table_name = fk.table_name
            INNER JOIN all_cons_columns pk_cols
                ON pk_cols.owner = pk.owner
               AND pk_cols.constraint_name = pk.constraint_name
               AND pk_cols.table_name = pk.table_name
               AND pk_cols.position = fk_cols.position
            LEFT JOIN (
                SELECT DISTINCT table_owner, table_name, column_name
                FROM all_ind_columns
            ) idx
                ON idx.table_owner = fk.owner
               AND idx.table_name = fk.table_name
               AND idx.column_name = fk_cols.column_name
            LEFT JOIN (
                SELECT DISTINCT acc.owner, acc.table_name, acc.column_name
                FROM all_constraints ac
                INNER JOIN all_cons_columns acc
                    ON acc.owner = ac.owner
                   AND acc.constraint_name = ac.constraint_name
                   AND acc.table_name = ac.table_name
                WHERE ac.constraint_type IN ('P', 'U')
            ) uq
                ON uq.owner = fk.owner
               AND uq.table_name = fk.table_name
               AND uq.column_name = fk_cols.column_name
            WHERE fk.constraint_type = 'R'
              AND fk.owner NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS')
              AND pk.owner NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS')
            ORDER BY pk.owner, pk.table_name, pk_cols.column_name,
                     fk.owner, fk.table_name, fk_cols.column_name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var deleteRule = reader.GetString(reader.GetOrdinal("delete_rule"));

            relationships.Add(new RelationshipModel
            {
                Type = RelationshipType.Explicit,
                ConstraintName = reader.GetString(reader.GetOrdinal("constraint_name")),
                ChildSchema = reader.GetString(reader.GetOrdinal("child_schema")),
                ChildTable = reader.GetString(reader.GetOrdinal("child_table")),
                ChildColumn = reader.GetString(reader.GetOrdinal("child_column")),
                ParentSchema = reader.GetString(reader.GetOrdinal("parent_schema")),
                ParentTable = reader.GetString(reader.GetOrdinal("parent_table")),
                ParentColumn = reader.GetString(reader.GetOrdinal("parent_column")),
                DeleteAction = MapDeleteAction(deleteRule),
                UpdateAction = "NO ACTION",
                IsEnabled = string.Equals(reader.GetString(reader.GetOrdinal("status")), "ENABLED", StringComparison.OrdinalIgnoreCase),
                IsTrusted = string.Equals(reader.GetString(reader.GetOrdinal("validated")), "VALIDATED", StringComparison.OrdinalIgnoreCase),
                IsIndexed = ReadBoolean(reader, "is_indexed"),
                Cardinality = ReadBoolean(reader, "is_unique_child_column") ? "One-to-One" : "Many-to-One"
            });
        }

        return relationships;
    }

    private static string MapDeleteAction(string deleteRule)
    {
        if (deleteRule.Equals("CASCADE", StringComparison.OrdinalIgnoreCase))
        {
            return "CASCADE";
        }

        if (deleteRule.Equals("SET NULL", StringComparison.OrdinalIgnoreCase))
        {
            return "SET NULL";
        }

        return "NO ACTION";
    }

    private static bool ReadBoolean(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return false;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            bool boolValue => boolValue,
            int intValue => intValue != 0,
            long longValue => longValue != 0,
            short shortValue => shortValue != 0,
            byte byteValue => byteValue != 0,
            decimal decimalValue => decimalValue != 0,
            _ => Convert.ToBoolean(value)
        };
    }
}
