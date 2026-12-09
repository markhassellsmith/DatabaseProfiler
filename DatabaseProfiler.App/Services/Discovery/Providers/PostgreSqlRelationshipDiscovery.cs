using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Npgsql;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class PostgreSqlRelationshipDiscovery
{
    public static async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var connectionString = PostgreSqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new NpgsqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        var relationships = await LoadExplicitRelationshipsAsync(sqlConnection, cancellationToken);
        relationships.AddRange(await LoadSuggestedRelationshipsAsync(sqlConnection, cancellationToken));

        return new RelationshipBrowserViewModel
        {
            Relationships = relationships
        };
    }

    private static async Task<List<RelationshipModel>> LoadExplicitRelationshipsAsync(
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var relationships = new List<RelationshipModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                con.conname AS constraint_name,
                child_ns.nspname AS child_schema,
                child_cls.relname AS child_table,
                child_att.attname AS child_column,
                parent_ns.nspname AS parent_schema,
                parent_cls.relname AS parent_table,
                parent_att.attname AS parent_column,
                CASE con.confdeltype
                    WHEN 'a' THEN 'NO ACTION'
                    WHEN 'r' THEN 'RESTRICT'
                    WHEN 'c' THEN 'CASCADE'
                    WHEN 'n' THEN 'SET NULL'
                    WHEN 'd' THEN 'SET DEFAULT'
                END AS delete_action,
                CASE con.confupdtype
                    WHEN 'a' THEN 'NO ACTION'
                    WHEN 'r' THEN 'RESTRICT'
                    WHEN 'c' THEN 'CASCADE'
                    WHEN 'n' THEN 'SET NULL'
                    WHEN 'd' THEN 'SET DEFAULT'
                END AS update_action,
                con.convalidated AS is_trusted,
                EXISTS (
                    SELECT 1
                    FROM pg_index idx
                    WHERE idx.indrelid = child_cls.oid
                      AND child_att.attnum = ANY(idx.indkey)
                ) AS is_indexed,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM pg_index idx
                    WHERE idx.indrelid = child_cls.oid
                      AND idx.indisunique
                      AND idx.indpred IS NULL
                      AND idx.indkey::smallint[] = con.conkey
                ) THEN 'One-to-One' ELSE 'Many-to-One' END AS cardinality
            FROM pg_constraint con
            INNER JOIN pg_class child_cls ON child_cls.oid = con.conrelid
            INNER JOIN pg_namespace child_ns ON child_ns.oid = child_cls.relnamespace
            INNER JOIN pg_class parent_cls ON parent_cls.oid = con.confrelid
            INNER JOIN pg_namespace parent_ns ON parent_ns.oid = parent_cls.relnamespace
            CROSS JOIN LATERAL unnest(con.conkey) WITH ORDINALITY AS child_key(attnum, ordinality)
            CROSS JOIN LATERAL unnest(con.confkey) WITH ORDINALITY AS parent_key(attnum, ordinality)
            INNER JOIN pg_attribute child_att ON child_att.attrelid = child_cls.oid AND child_att.attnum = child_key.attnum
            INNER JOIN pg_attribute parent_att ON parent_att.attrelid = parent_cls.oid AND parent_att.attnum = parent_key.attnum
            WHERE con.contype = 'f'
              AND child_key.ordinality = parent_key.ordinality
              AND child_ns.nspname NOT IN ('information_schema', 'pg_catalog')
              AND parent_ns.nspname NOT IN ('information_schema', 'pg_catalog')
            ORDER BY parent_ns.nspname, parent_cls.relname, parent_att.attname,
                     child_ns.nspname, child_cls.relname, child_att.attname;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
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
                DeleteAction = reader.GetString(reader.GetOrdinal("delete_action")),
                UpdateAction = reader.GetString(reader.GetOrdinal("update_action")),
                IsEnabled = true,
                IsTrusted = reader.GetBoolean(reader.GetOrdinal("is_trusted")),
                IsIndexed = reader.GetBoolean(reader.GetOrdinal("is_indexed")),
                Cardinality = reader.GetString(reader.GetOrdinal("cardinality"))
            });
        }

        return relationships;
    }

    private static async Task<List<RelationshipModel>> LoadSuggestedRelationshipsAsync(
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var suggestions = new List<RelationshipModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            WITH columns_by_table AS (
                SELECT
                    ns.nspname AS schema_name,
                    cls.relname AS table_name,
                    att.attname AS column_name,
                    att.atttypid AS type_oid
                FROM pg_attribute att
                INNER JOIN pg_class cls ON cls.oid = att.attrelid
                INNER JOIN pg_namespace ns ON ns.oid = cls.relnamespace
                WHERE cls.relkind IN ('r', 'p')
                  AND att.attnum > 0
                  AND NOT att.attisdropped
                  AND ns.nspname NOT IN ('information_schema', 'pg_catalog')
                  AND ns.nspname NOT LIKE 'pg_toast%'
            ), potential_fks AS (
                SELECT
                    child.schema_name AS child_schema,
                    child.table_name AS child_table,
                    child.column_name AS child_column,
                    parent.schema_name AS parent_schema,
                    parent.table_name AS parent_table,
                    parent.column_name AS parent_column,
                    CASE
                        WHEN lower(child.column_name) = lower(parent.table_name || 'id')
                             AND lower(parent.column_name) IN ('id', lower(parent.table_name || 'id')) THEN 'High'
                        WHEN lower(child.column_name) = lower(parent.table_name || '_id')
                             AND lower(parent.column_name) IN ('id', lower(parent.table_name || '_id')) THEN 'High'
                        WHEN lower(child.column_name) LIKE '%' || lower(parent.table_name) || '%'
                             AND (lower(child.column_name) LIKE '%id' OR lower(child.column_name) LIKE '%_id')
                             AND lower(parent.column_name) = 'id' THEN 'Medium'
                        ELSE 'Low'
                    END AS confidence
                FROM columns_by_table child
                INNER JOIN columns_by_table parent
                    ON parent.schema_name = child.schema_name
                   AND parent.table_name <> child.table_name
                   AND parent.type_oid = child.type_oid
                WHERE (lower(child.column_name) LIKE '%id' OR lower(child.column_name) LIKE '%_id')
                  AND lower(child.column_name) NOT IN ('id', 'uid')
                  AND (lower(parent.column_name) = 'id'
                       OR lower(parent.column_name) LIKE lower(parent.table_name || '%id'))
                  AND NOT EXISTS (
                      SELECT 1
                      FROM pg_constraint con
                      INNER JOIN pg_class child_cls ON child_cls.oid = con.conrelid
                      INNER JOIN pg_namespace child_ns ON child_ns.oid = child_cls.relnamespace
                      INNER JOIN pg_class parent_cls ON parent_cls.oid = con.confrelid
                      INNER JOIN pg_namespace parent_ns ON parent_ns.oid = parent_cls.relnamespace
                      WHERE con.contype = 'f'
                        AND child_cls.relname = child.table_name
                        AND child_ns.nspname = child.schema_name
                        AND parent_cls.relname = parent.table_name
                        AND parent_ns.nspname = parent.schema_name
                        AND child.column_name = ANY (
                            SELECT att.attname
                            FROM pg_attribute att
                            WHERE att.attrelid = con.conrelid
                              AND att.attnum = ANY(con.conkey)
                        )
                  )
            )
            SELECT DISTINCT
                child_schema,
                child_table,
                child_column,
                parent_schema,
                parent_table,
                parent_column,
                confidence
            FROM potential_fks
            WHERE confidence IN ('High', 'Medium')
            ORDER BY confidence DESC, parent_schema, parent_table, parent_column,
                     child_schema, child_table, child_column;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            suggestions.Add(new RelationshipModel
            {
                Type = RelationshipType.Suggested,
                Confidence = reader.GetString(reader.GetOrdinal("confidence")) == "High"
                    ? ConfidenceLevel.High
                    : ConfidenceLevel.Medium,
                ChildSchema = reader.GetString(reader.GetOrdinal("child_schema")),
                ChildTable = reader.GetString(reader.GetOrdinal("child_table")),
                ChildColumn = reader.GetString(reader.GetOrdinal("child_column")),
                ParentSchema = reader.GetString(reader.GetOrdinal("parent_schema")),
                ParentTable = reader.GetString(reader.GetOrdinal("parent_table")),
                ParentColumn = reader.GetString(reader.GetOrdinal("parent_column")),
                Cardinality = "Many-to-One (Suggested)",
                IsEnabled = true,
                IsTrusted = true,
                IsIndexed = false
            });
        }

        return suggestions;
    }
}
