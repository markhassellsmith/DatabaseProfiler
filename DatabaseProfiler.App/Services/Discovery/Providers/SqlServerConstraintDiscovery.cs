using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class SqlServerConstraintDiscovery
{
    public static async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        var constraints = new List<ConstraintModel>();

        // Load all constraint types
        constraints.AddRange(await LoadPrimaryKeyConstraintsAsync(sqlConnection, databaseName, cancellationToken));
        constraints.AddRange(await LoadForeignKeyConstraintsAsync(sqlConnection, databaseName, cancellationToken));
        constraints.AddRange(await LoadUniqueConstraintsAsync(sqlConnection, databaseName, cancellationToken));
        constraints.AddRange(await LoadCheckConstraintsAsync(sqlConnection, databaseName, cancellationToken));
        constraints.AddRange(await LoadNotNullConstraintsAsync(sqlConnection, databaseName, cancellationToken));

        return new ConstraintBrowserViewModel
        {
            ServerName = connection.ServerName,
            DatabaseName = databaseName,
            Constraints = constraints
        };
    }

    private static async Task<List<ConstraintModel>> LoadPrimaryKeyConstraintsAsync(
        SqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                SCHEMA_NAME(t.schema_id) AS schema_name,
                t.name AS table_name,
                i.name AS constraint_name,
                STRING_AGG(c.name, ', ') WITHIN GROUP (ORDER BY ic.key_ordinal) AS column_names
            FROM sys.tables t
            INNER JOIN sys.indexes i ON i.object_id = t.object_id
            INNER JOIN sys.index_columns ic ON ic.object_id = t.object_id AND ic.index_id = i.index_id
            INNER JOIN sys.columns c ON c.object_id = t.object_id AND c.column_id = ic.column_id
            WHERE i.type = 1  -- CLUSTERED (primary key)
              AND i.is_primary_key = 1
            GROUP BY SCHEMA_NAME(t.schema_id), t.name, i.name
            ORDER BY SCHEMA_NAME(t.schema_id), t.name, i.name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.PrimaryKey,
                Name = reader.GetString(2),
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = reader.GetString(3),
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadForeignKeyConstraintsAsync(
        SqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                SCHEMA_NAME(fk_t.schema_id) AS child_schema,
                fk_t.name AS child_table,
                fk.name AS constraint_name,
                STRING_AGG(CAST(fk_c.name AS nvarchar(max)), ', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id) AS child_columns,
                SCHEMA_NAME(pk_t.schema_id) AS referenced_schema,
                pk_t.name AS referenced_table,
                STRING_AGG(CAST(pk_c.name AS nvarchar(max)), ', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id) AS referenced_columns,
                CASE fk.delete_referential_action
                    WHEN 0 THEN 'NO ACTION'
                    WHEN 1 THEN 'CASCADE'
                    WHEN 2 THEN 'SET NULL'
                    WHEN 3 THEN 'SET DEFAULT'
                END AS delete_action,
                fk.is_disabled
            FROM sys.foreign_keys fk
            INNER JOIN sys.tables fk_t ON fk_t.object_id = fk.parent_object_id
            INNER JOIN sys.tables pk_t ON pk_t.object_id = fk.referenced_object_id
            INNER JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
            INNER JOIN sys.columns fk_c ON fk_c.object_id = fk_t.object_id AND fk_c.column_id = fkc.parent_column_id
            INNER JOIN sys.columns pk_c ON pk_c.object_id = pk_t.object_id AND pk_c.column_id = fkc.referenced_column_id
            GROUP BY
                fk.object_id,
                SCHEMA_NAME(fk_t.schema_id), fk_t.name, fk.name,
                SCHEMA_NAME(pk_t.schema_id), pk_t.name,
                fk.delete_referential_action, fk.is_disabled
            ORDER BY SCHEMA_NAME(fk_t.schema_id), fk_t.name, fk.name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.ForeignKey,
                Name = reader.GetString(2),
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = reader.GetString(3),
                ReferencedSchema = reader.GetString(4),
                ReferencedTable = reader.GetString(5),
                ReferencedColumns = reader.GetString(6),
                DeleteAction = reader.GetString(7),
                IsEnabled = !reader.GetBoolean(8),
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadUniqueConstraintsAsync(
        SqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                SCHEMA_NAME(t.schema_id) AS schema_name,
                t.name AS table_name,
                i.name AS constraint_name,
                STRING_AGG(c.name, ', ') WITHIN GROUP (ORDER BY ic.key_ordinal) AS column_names,
                i.is_disabled
            FROM sys.tables t
            INNER JOIN sys.indexes i ON i.object_id = t.object_id
            INNER JOIN sys.index_columns ic ON ic.object_id = t.object_id AND ic.index_id = i.index_id
            INNER JOIN sys.columns c ON c.object_id = t.object_id AND c.column_id = ic.column_id
            WHERE (i.type = 2 OR i.type = 1)  -- NONCLUSTERED or CLUSTERED
              AND i.is_unique = 1
              AND i.is_primary_key = 0
            GROUP BY SCHEMA_NAME(t.schema_id), t.name, i.name, i.is_disabled
            ORDER BY SCHEMA_NAME(t.schema_id), t.name, i.name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Unique,
                Name = reader.GetString(2),
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = reader.GetString(3),
                IsEnabled = !reader.GetBoolean(4),
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadCheckConstraintsAsync(
        SqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                SCHEMA_NAME(t.schema_id) AS schema_name,
                t.name AS table_name,
                chk.name AS constraint_name,
                chk.definition AS check_condition,
                chk.is_disabled
            FROM sys.check_constraints chk
            INNER JOIN sys.tables t ON t.object_id = chk.parent_object_id
            ORDER BY SCHEMA_NAME(t.schema_id), t.name, chk.name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Check,
                Name = reader.GetString(2),
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = "N/A",
                CheckCondition = reader.GetString(3),
                IsEnabled = !reader.GetBoolean(4),
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadNotNullConstraintsAsync(
        SqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                SCHEMA_NAME(t.schema_id) AS schema_name,
                t.name AS table_name,
                c.name AS column_name
            FROM sys.columns c
            INNER JOIN sys.tables t ON t.object_id = c.object_id
            WHERE c.is_nullable = 0
            ORDER BY SCHEMA_NAME(t.schema_id), t.name, c.name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.NotNull,
                Name = $"NN_{reader.GetString(1)}_{reader.GetString(2)}",
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = reader.GetString(2),
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }
}
