using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class SqlServerRelationshipDiscovery
{
    public static async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var relationships = await LoadRelationshipsAsync(connection, databaseName, cancellationToken);
        var suggestedRelationships = await LoadSuggestedRelationshipsAsync(connection, databaseName, cancellationToken);

        var allRelationships = new List<RelationshipModel>(relationships);
        allRelationships.AddRange(suggestedRelationships);

        return new RelationshipBrowserViewModel
        {
            Relationships = allRelationships
        };
    }

    private static async Task<List<RelationshipModel>> LoadRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var relationships = new List<RelationshipModel>();

        var connectionString = connection.BuildConnectionString(databaseName);
        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandTimeout = 300;
        command.CommandText = @"
            SELECT 
                fk.name AS ConstraintName,
                SCHEMA_NAME(parent_obj.schema_id) AS ChildSchema,
                parent_obj.name AS ChildTable,
                parent_col.name AS ChildColumn,
                SCHEMA_NAME(referenced_obj.schema_id) AS ParentSchema,
                referenced_obj.name AS ParentTable,
                referenced_col.name AS ParentColumn,
                fk.delete_referential_action_desc AS DeleteAction,
                fk.update_referential_action_desc AS UpdateAction,
                fk.is_disabled AS IsDisabled,
                fk.is_not_trusted AS IsNotTrusted,
                CASE 
                    WHEN EXISTS (
                        SELECT 1 
                        FROM sys.index_columns ic
                        INNER JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                        WHERE ic.object_id = fkc.parent_object_id
                          AND ic.column_id = fkc.parent_column_id
                          AND i.is_hypothetical = 0
                    ) THEN CAST(1 AS bit)
                    ELSE CAST(0 AS bit)
                END AS IsIndexed,
                CASE
                    WHEN EXISTS (
                        SELECT 1
                        FROM sys.index_columns ic
                        INNER JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                        WHERE ic.object_id = fkc.parent_object_id
                          AND ic.column_id = fkc.parent_column_id
                          AND i.is_unique = 1
                          AND i.is_hypothetical = 0
                    ) THEN 'One-to-One'
                    ELSE 'Many-to-One'
                END AS Cardinality
            FROM sys.foreign_keys fk
            INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
            INNER JOIN sys.objects parent_obj ON fkc.parent_object_id = parent_obj.object_id
            INNER JOIN sys.columns parent_col ON fkc.parent_object_id = parent_col.object_id 
                AND fkc.parent_column_id = parent_col.column_id
            INNER JOIN sys.objects referenced_obj ON fkc.referenced_object_id = referenced_obj.object_id
            INNER JOIN sys.columns referenced_col ON fkc.referenced_object_id = referenced_col.object_id 
                AND fkc.referenced_column_id = referenced_col.column_id
            ORDER BY 
                ParentSchema,
                ParentTable,
                ParentColumn,
                ChildSchema,
                ChildTable,
                ChildColumn";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var constraintNameOrdinal = reader.GetOrdinal("ConstraintName");
        var childSchemaOrdinal = reader.GetOrdinal("ChildSchema");
        var childTableOrdinal = reader.GetOrdinal("ChildTable");
        var childColumnOrdinal = reader.GetOrdinal("ChildColumn");
        var parentSchemaOrdinal = reader.GetOrdinal("ParentSchema");
        var parentTableOrdinal = reader.GetOrdinal("ParentTable");
        var parentColumnOrdinal = reader.GetOrdinal("ParentColumn");
        var deleteActionOrdinal = reader.GetOrdinal("DeleteAction");
        var updateActionOrdinal = reader.GetOrdinal("UpdateAction");
        var isDisabledOrdinal = reader.GetOrdinal("IsDisabled");
        var isNotTrustedOrdinal = reader.GetOrdinal("IsNotTrusted");
        var isIndexedOrdinal = reader.GetOrdinal("IsIndexed");
        var cardinalityOrdinal = reader.GetOrdinal("Cardinality");

        while (await reader.ReadAsync(cancellationToken))
        {
            relationships.Add(new RelationshipModel
            {
                Type = RelationshipType.Explicit,
                ConstraintName = reader.GetString(constraintNameOrdinal),
                ChildSchema = reader.GetString(childSchemaOrdinal),
                ChildTable = reader.GetString(childTableOrdinal),
                ChildColumn = reader.GetString(childColumnOrdinal),
                ParentSchema = reader.GetString(parentSchemaOrdinal),
                ParentTable = reader.GetString(parentTableOrdinal),
                ParentColumn = reader.GetString(parentColumnOrdinal),
                DeleteAction = reader.GetString(deleteActionOrdinal),
                UpdateAction = reader.GetString(updateActionOrdinal),
                IsEnabled = !reader.GetBoolean(isDisabledOrdinal),
                IsTrusted = !reader.GetBoolean(isNotTrustedOrdinal),
                IsIndexed = reader.GetBoolean(isIndexedOrdinal),
                Cardinality = reader.GetString(cardinalityOrdinal)
            });
        }

        return relationships;
    }

    private static async Task<List<RelationshipModel>> LoadSuggestedRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var suggestedRelationships = new List<RelationshipModel>();

        var connectionString = connection.BuildConnectionString(databaseName);
        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandTimeout = 300;
        command.CommandText = @"
            WITH PotentialFKs AS (
                SELECT 
                    child_schema = SCHEMA_NAME(child_t.schema_id),
                    child_table = child_t.name,
                    child_column = child_c.name,
                    child_type = TYPE_NAME(child_c.user_type_id),
                    parent_schema = SCHEMA_NAME(parent_t.schema_id),
                    parent_table = parent_t.name,
                    parent_column = parent_c.name,
                    parent_type = TYPE_NAME(parent_c.user_type_id),
                    confidence = CASE
                        WHEN child_c.name IN ('ID', 'Id') AND parent_c.name IN ('ID', 'Id') THEN 'Excluded'
                        WHEN child_c.name = parent_t.name + 'ID' 
                             AND parent_c.name IN ('ID', parent_t.name + 'ID')
                             AND child_c.name NOT IN ('ID', 'Id') THEN 'High'
                        WHEN child_c.name = parent_t.name + '_ID' 
                             AND parent_c.name IN ('ID', parent_t.name + '_ID')
                             AND child_c.name NOT IN ('ID', 'Id') THEN 'High'
                        WHEN child_c.name LIKE '%' + parent_t.name + '%' 
                             AND (child_c.name LIKE '%ID' OR child_c.name LIKE '%_ID')
                             AND child_c.name NOT IN ('ID', 'Id')
                             AND LEN(child_c.name) > 2 THEN 'Medium'
                        WHEN child_c.name LIKE parent_t.name + '%' 
                             AND parent_c.name = 'ID' 
                             AND child_c.name NOT IN ('ID', 'Id')
                             AND (child_c.name LIKE '%ID' OR child_c.name LIKE '%_ID')
                             AND LEN(child_c.name) > 2 THEN 'Medium'
                        ELSE 'Low'
                    END
                FROM sys.tables child_t
                INNER JOIN sys.columns child_c ON child_t.object_id = child_c.object_id
                INNER JOIN sys.tables parent_t ON parent_t.name <> child_t.name
                INNER JOIN sys.columns parent_c ON parent_t.object_id = parent_c.object_id
                WHERE 
                    (child_c.name LIKE '%ID' OR child_c.name LIKE '%_ID')
                    AND (parent_c.name = 'ID' OR parent_c.name LIKE parent_t.name + '%ID')
                    AND child_c.user_type_id = parent_c.user_type_id
                    AND NOT EXISTS (
                        SELECT 1 
                        FROM sys.foreign_keys fk
                        INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
                        WHERE fkc.parent_object_id = child_t.object_id
                          AND fkc.parent_column_id = child_c.column_id
                          AND fkc.referenced_object_id = parent_t.object_id
                          AND fkc.referenced_column_id = parent_c.column_id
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
            FROM PotentialFKs
            WHERE confidence IN ('High', 'Medium')
            ORDER BY
                confidence DESC,
                parent_schema,
                parent_table,
                parent_column,
                child_schema,
                child_table,
                child_column";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var childSchemaOrdinal = reader.GetOrdinal("child_schema");
        var childTableOrdinal = reader.GetOrdinal("child_table");
        var childColumnOrdinal = reader.GetOrdinal("child_column");
        var parentSchemaOrdinal = reader.GetOrdinal("parent_schema");
        var parentTableOrdinal = reader.GetOrdinal("parent_table");
        var parentColumnOrdinal = reader.GetOrdinal("parent_column");
        var confidenceOrdinal = reader.GetOrdinal("confidence");

        while (await reader.ReadAsync(cancellationToken))
        {
            var confidenceStr = reader.GetString(confidenceOrdinal);
            var confidence = confidenceStr switch
            {
                "High" => ConfidenceLevel.High,
                "Medium" => ConfidenceLevel.Medium,
                "Low" => ConfidenceLevel.Low,
                _ => ConfidenceLevel.Low
            };

            suggestedRelationships.Add(new RelationshipModel
            {
                Type = RelationshipType.Suggested,
                Confidence = confidence,
                ChildSchema = reader.GetString(childSchemaOrdinal),
                ChildTable = reader.GetString(childTableOrdinal),
                ChildColumn = reader.GetString(childColumnOrdinal),
                ParentSchema = reader.GetString(parentSchemaOrdinal),
                ParentTable = reader.GetString(parentTableOrdinal),
                ParentColumn = reader.GetString(parentColumnOrdinal),
                Cardinality = "Many-to-One (Suggested)",
                IsEnabled = true,
                IsTrusted = true,
                IsIndexed = false
            });
        }

        return suggestedRelationships;
    }
}
