using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using MySqlConnector;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MySqlConstraintDiscovery
{
    public static async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var connectionString = MySqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new MySqlConnection(connectionString);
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
        MySqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                TABLE_SCHEMA AS schema_name,
                TABLE_NAME AS table_name,
                CONSTRAINT_NAME,
                GROUP_CONCAT(COLUMN_NAME ORDER BY ORDINAL_POSITION SEPARATOR ', ') AS column_names
            FROM INFORMATION_SCHEMA.KEY_COLUMN_USAGE
            WHERE TABLE_SCHEMA = '{EscapeString(databaseName)}'
              AND CONSTRAINT_NAME = 'PRIMARY'
            GROUP BY TABLE_SCHEMA, TABLE_NAME, CONSTRAINT_NAME
            ORDER BY TABLE_SCHEMA, TABLE_NAME, CONSTRAINT_NAME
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
        MySqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                rc.CONSTRAINT_SCHEMA AS child_schema,
                rc.TABLE_NAME AS child_table,
                rc.CONSTRAINT_NAME,
                GROUP_CONCAT(kcu.COLUMN_NAME ORDER BY kcu.ORDINAL_POSITION SEPARATOR ', ') AS child_columns,
                rc.REFERENCED_TABLE_SCHEMA AS referenced_schema,
                rc.REFERENCED_TABLE_NAME AS referenced_table,
                GROUP_CONCAT(kcu.REFERENCED_COLUMN_NAME ORDER BY kcu.ORDINAL_POSITION SEPARATOR ', ') AS referenced_columns,
                COALESCE(rc.DELETE_RULE, 'RESTRICT') AS delete_rule
            FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS rc
            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                ON kcu.CONSTRAINT_SCHEMA = rc.CONSTRAINT_SCHEMA
               AND kcu.CONSTRAINT_NAME = rc.CONSTRAINT_NAME
               AND kcu.TABLE_NAME = rc.TABLE_NAME
            WHERE rc.CONSTRAINT_SCHEMA = '{EscapeString(databaseName)}'
            GROUP BY rc.CONSTRAINT_SCHEMA, rc.TABLE_NAME, rc.CONSTRAINT_NAME,
                     rc.REFERENCED_TABLE_SCHEMA, rc.REFERENCED_TABLE_NAME, rc.DELETE_RULE
            ORDER BY rc.CONSTRAINT_SCHEMA, rc.TABLE_NAME, rc.CONSTRAINT_NAME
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
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadUniqueConstraintsAsync(
        MySqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                STAT.TABLE_SCHEMA AS schema_name,
                STAT.TABLE_NAME AS table_name,
                STAT.INDEX_NAME AS constraint_name,
                GROUP_CONCAT(STAT.COLUMN_NAME ORDER BY STAT.SEQ_IN_INDEX SEPARATOR ', ') AS column_names
            FROM INFORMATION_SCHEMA.STATISTICS STAT
            INNER JOIN INFORMATION_SCHEMA.TABLES t
                ON t.TABLE_SCHEMA = STAT.TABLE_SCHEMA
               AND t.TABLE_NAME = STAT.TABLE_NAME
            WHERE STAT.TABLE_SCHEMA = '{EscapeString(databaseName)}'
              AND STAT.NON_UNIQUE = 0
              AND STAT.INDEX_NAME <> 'PRIMARY'
            GROUP BY STAT.TABLE_SCHEMA, STAT.TABLE_NAME, STAT.INDEX_NAME
            ORDER BY STAT.TABLE_SCHEMA, STAT.TABLE_NAME, STAT.INDEX_NAME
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
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadCheckConstraintsAsync(
        MySqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        // MySQL 8.0.16+ supports CHECK constraints
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                CONSTRAINT_SCHEMA AS schema_name,
                TABLE_NAME AS table_name,
                CONSTRAINT_NAME,
                CHECK_CLAUSE AS check_condition
            FROM INFORMATION_SCHEMA.CHECK_CONSTRAINTS
            WHERE CONSTRAINT_SCHEMA = '{EscapeString(databaseName)}'
            ORDER BY CONSTRAINT_SCHEMA, TABLE_NAME, CONSTRAINT_NAME
            """;

        var checkRows = new List<(string SchemaName, string TableName, string Name, string Condition)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                checkRows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            }
        }

        foreach (var checkRow in checkRows)
        {
            var tableColumns = await LoadTableColumnNamesAsync(sqlConnection, checkRow.SchemaName, checkRow.TableName, cancellationToken);
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Check,
                Name = checkRow.Name,
                SchemaName = checkRow.SchemaName,
                TableName = checkRow.TableName,
                Columns = CheckConstraintColumnExtractor.ExtractColumns(checkRow.Condition, tableColumns, DatabaseProviderType.MySql),
                CheckCondition = checkRow.Condition,
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<IReadOnlyList<string>> LoadTableColumnNamesAsync(
        MySqlConnection sqlConnection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table ORDER BY ORDINAL_POSITION;";
        command.Parameters.AddWithValue("@schema", schemaName);
        command.Parameters.AddWithValue("@table", tableName);

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static async Task<List<ConstraintModel>> LoadNotNullConstraintsAsync(
        MySqlConnection sqlConnection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                TABLE_SCHEMA AS schema_name,
                TABLE_NAME AS table_name,
                COLUMN_NAME AS column_name,
                CONCAT('NN_', TABLE_NAME, '_', COLUMN_NAME) AS constraint_name
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = '{EscapeString(databaseName)}'
              AND IS_NULLABLE = 'NO'
            ORDER BY TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.NotNull,
                Name = reader.GetString(3),
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = reader.GetString(2),
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static string EscapeString(string value)
    {
        return value?.Replace("'", "''") ?? string.Empty;
    }
}
