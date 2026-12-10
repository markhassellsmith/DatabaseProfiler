using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Npgsql;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class PostgreSqlConstraintDiscovery
{
    public static async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var connectionString = PostgreSqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new NpgsqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        var constraints = new List<ConstraintModel>();

        // Load all constraint types
        constraints.AddRange(await LoadPrimaryKeyConstraintsAsync(sqlConnection, cancellationToken));
        constraints.AddRange(await LoadForeignKeyConstraintsAsync(sqlConnection, cancellationToken));
        constraints.AddRange(await LoadUniqueConstraintsAsync(sqlConnection, cancellationToken));
        constraints.AddRange(await LoadCheckConstraintsAsync(sqlConnection, cancellationToken));
        constraints.AddRange(await LoadNotNullConstraintsAsync(sqlConnection, cancellationToken));

        return new ConstraintBrowserViewModel
        {
            ServerName = connection.ServerName,
            DatabaseName = databaseName,
            Constraints = constraints
        };
    }

    private static async Task<List<ConstraintModel>> LoadPrimaryKeyConstraintsAsync(
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.table_schema,
                t.table_name,
                c.constraint_name,
                STRING_AGG(a.attname, ', ' ORDER BY a.attname) AS column_names
            FROM information_schema.table_constraints c
            INNER JOIN information_schema.tables t
                ON t.table_name = c.table_name
               AND t.table_schema = c.table_schema
            INNER JOIN information_schema.key_column_usage kcu
                ON kcu.constraint_name = c.constraint_name
               AND kcu.table_schema = c.table_schema
               AND kcu.table_name = c.table_name
            INNER JOIN pg_attribute a
                ON a.attname = kcu.column_name
            INNER JOIN pg_class pc
                ON pc.relname = c.table_name
               AND a.attrelid = pc.oid
            WHERE c.constraint_type = 'PRIMARY KEY'
              AND t.table_schema NOT IN ('pg_catalog', 'information_schema')
            GROUP BY t.table_schema, t.table_name, c.constraint_name
            ORDER BY t.table_schema, t.table_name, c.constraint_name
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
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                tc.table_schema AS child_schema,
                tc.table_name AS child_table,
                tc.constraint_name,
                STRING_AGG(DISTINCT kcu.column_name, ', ' ORDER BY kcu.column_name) AS child_columns,
                ccu.table_schema AS referenced_schema,
                ccu.table_name AS referenced_table,
                STRING_AGG(DISTINCT ccu.column_name, ', ' ORDER BY ccu.column_name) AS referenced_columns
            FROM information_schema.table_constraints tc
            INNER JOIN information_schema.key_column_usage kcu
                ON tc.constraint_name = kcu.constraint_name
               AND tc.table_schema = kcu.table_schema
               AND tc.table_name = kcu.table_name
            INNER JOIN information_schema.constraint_column_usage ccu
                ON ccu.constraint_name = tc.constraint_name
               AND ccu.table_schema = tc.constraint_schema
            WHERE tc.constraint_type = 'FOREIGN KEY'
              AND tc.table_schema NOT IN ('pg_catalog', 'information_schema')
            GROUP BY tc.table_schema, tc.table_name, tc.constraint_name,
                     ccu.table_schema, ccu.table_name
            ORDER BY tc.table_schema, tc.table_name, tc.constraint_name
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
                DeleteAction = "CASCADE",  // PostgreSQL default, specific delete rules would need pg_constraint query
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadUniqueConstraintsAsync(
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.table_schema,
                t.table_name,
                c.constraint_name,
                STRING_AGG(kcu.column_name, ', ' ORDER BY kcu.ordinal_position) AS column_names
            FROM information_schema.table_constraints c
            INNER JOIN information_schema.tables t
                ON t.table_name = c.table_name
               AND t.table_schema = c.table_schema
            INNER JOIN information_schema.key_column_usage kcu
                ON kcu.constraint_name = c.constraint_name
               AND kcu.table_schema = c.table_schema
               AND kcu.table_name = c.table_name
            WHERE c.constraint_type = 'UNIQUE'
              AND t.table_schema NOT IN ('pg_catalog', 'information_schema')
            GROUP BY t.table_schema, t.table_name, c.constraint_name
            ORDER BY t.table_schema, t.table_name, c.constraint_name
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
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.table_schema,
                t.table_name,
                c.constraint_name,
                pg_get_constraintdef(con.oid) AS check_definition
            FROM information_schema.table_constraints c
            INNER JOIN information_schema.tables t
                ON t.table_name = c.table_name
               AND t.table_schema = c.table_schema
            INNER JOIN pg_constraint con
                ON con.conname = c.constraint_name
            INNER JOIN pg_class pc
                ON pc.oid = con.conrelid
               AND pc.relname = c.table_name
            INNER JOIN pg_namespace pn
                ON pn.oid = pc.relnamespace
               AND pn.nspname = c.table_schema
            WHERE c.constraint_type = 'CHECK'
              AND t.table_schema NOT IN ('pg_catalog', 'information_schema')
            ORDER BY t.table_schema, t.table_name, c.constraint_name
            """;

        var checkRows = new List<(string SchemaName, string TableName, string Name, string Condition)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var definition = reader.GetString(3);
                var checkCondition = definition.Contains("CHECK", StringComparison.OrdinalIgnoreCase)
                    ? definition[(definition.IndexOf("CHECK", StringComparison.OrdinalIgnoreCase) + 5)..].Trim()
                    : definition;

                checkRows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), checkCondition));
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
                Columns = CheckConstraintColumnExtractor.ExtractColumns(checkRow.Condition, tableColumns, DatabaseProviderType.PostgreSql),
                CheckCondition = checkRow.Condition,
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<IReadOnlyList<string>> LoadTableColumnNamesAsync(
        NpgsqlConnection sqlConnection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = "SELECT column_name FROM information_schema.columns WHERE table_schema = @schema AND table_name = @table ORDER BY ordinal_position;";
        command.Parameters.AddWithValue("schema", schemaName);
        command.Parameters.AddWithValue("table", tableName);

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static async Task<List<ConstraintModel>> LoadNotNullConstraintsAsync(
        NpgsqlConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.table_schema,
                t.table_name,
                a.attname AS column_name,
                'NN_' || t.table_name || '_' || a.attname AS constraint_name
            FROM pg_attribute a
            INNER JOIN pg_class pc
                ON pc.oid = a.attrelid
            INNER JOIN pg_namespace pn
                ON pn.oid = pc.relnamespace
            INNER JOIN information_schema.tables t
                ON t.table_name = pc.relname
               AND t.table_schema = pn.nspname
            WHERE a.attnotnull = true
              AND a.attnum > 0
              AND NOT a.attisdropped
              AND t.table_schema NOT IN ('pg_catalog', 'information_schema')
              AND pc.relkind = 'r'
            ORDER BY t.table_schema, t.table_name, a.attname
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
}
