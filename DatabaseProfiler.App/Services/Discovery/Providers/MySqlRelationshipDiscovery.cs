using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using MySqlConnector;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MySqlRelationshipDiscovery
{
    public static async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var connectionString = MySqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new MySqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        var relationships = new List<RelationshipModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                kcu.constraint_name,
                kcu.table_schema AS child_schema,
                kcu.table_name AS child_table,
                kcu.column_name AS child_column,
                kcu.referenced_table_schema AS parent_schema,
                kcu.referenced_table_name AS parent_table,
                kcu.referenced_column_name AS parent_column,
                rc.delete_rule AS delete_action,
                rc.update_rule AS update_action,
                EXISTS (
                    SELECT 1
                    FROM information_schema.statistics s
                    WHERE s.table_schema = kcu.table_schema
                      AND s.table_name = kcu.table_name
                      AND s.column_name = kcu.column_name
                ) AS is_indexed,
                EXISTS (
                    SELECT 1
                    FROM information_schema.statistics s
                    WHERE s.table_schema = kcu.table_schema
                      AND s.table_name = kcu.table_name
                      AND s.column_name = kcu.column_name
                      AND s.non_unique = 0
                ) AS is_unique_child
            FROM information_schema.key_column_usage kcu
            INNER JOIN information_schema.referential_constraints rc
                ON rc.constraint_schema = kcu.constraint_schema
               AND rc.constraint_name = kcu.constraint_name
            WHERE kcu.table_schema = DATABASE()
              AND kcu.referenced_table_name IS NOT NULL
            ORDER BY parent_schema, parent_table, parent_column, child_schema, child_table, child_column;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var uniqueChild = !reader.IsDBNull(reader.GetOrdinal("is_unique_child")) && Convert.ToBoolean(reader.GetValue(reader.GetOrdinal("is_unique_child")));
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
                IsTrusted = true,
                IsIndexed = !reader.IsDBNull(reader.GetOrdinal("is_indexed")) && Convert.ToBoolean(reader.GetValue(reader.GetOrdinal("is_indexed"))),
                Cardinality = uniqueChild ? "One-to-One" : "Many-to-One"
            });
        }

        return new RelationshipBrowserViewModel
        {
            Relationships = relationships
        };
    }
}
