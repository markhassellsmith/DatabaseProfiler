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
                c.name AS column_name,
                ic.key_ordinal
            FROM sys.tables t
            INNER JOIN sys.indexes i ON i.object_id = t.object_id
            INNER JOIN sys.index_columns ic ON ic.object_id = t.object_id AND ic.index_id = i.index_id
            INNER JOIN sys.columns c ON c.object_id = t.object_id AND c.column_id = ic.column_id
            WHERE i.type = 1
              AND i.is_primary_key = 1
            ORDER BY SCHEMA_NAME(t.schema_id), t.name, i.name, ic.key_ordinal
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var primaryKeys = new Dictionary<(string Schema, string Table, string Constraint), List<string>>(ConstraintKeyComparer.Instance);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = (reader.GetString(0), reader.GetString(1), reader.GetString(2));
            if (!primaryKeys.TryGetValue(key, out var columns))
            {
                columns = [];
                primaryKeys[key] = columns;
            }
            columns.Add(reader.GetString(3));
        }

        foreach (var (key, columns) in primaryKeys)
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.PrimaryKey,
                Name = key.Constraint,
                SchemaName = key.Schema,
                TableName = key.Table,
                Columns = JoinColumnNames(columns),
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
                fk_c.name AS child_column,
                fkc.constraint_column_id,
                SCHEMA_NAME(pk_t.schema_id) AS referenced_schema,
                pk_t.name AS referenced_table,
                pk_c.name AS referenced_column,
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
            INNER JOIN sys.columns pk_c ON pk_c.object_id = fk.referenced_object_id AND pk_c.column_id = fkc.referenced_column_id
            ORDER BY SCHEMA_NAME(fk_t.schema_id), fk_t.name, fk.name, fkc.constraint_column_id
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var foreignKeys = new Dictionary<(string Schema, string Table, string Constraint), ForeignKeyAggregate>(ConstraintKeyComparer.Instance);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = (reader.GetString(0), reader.GetString(1), reader.GetString(2));
            if (!foreignKeys.TryGetValue(key, out var aggregate))
            {
                aggregate = new ForeignKeyAggregate
                {
                    ReferencedSchema = reader.GetString(5),
                    ReferencedTable = reader.GetString(6),
                    DeleteAction = reader.GetString(8),
                    IsDisabled = reader.GetBoolean(9)
                };
                foreignKeys[key] = aggregate;
            }
            aggregate.ChildColumns.Add(reader.GetString(3));
            aggregate.ReferencedColumns.Add(reader.GetString(7));
        }

        foreach (var (key, aggregate) in foreignKeys)
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.ForeignKey,
                Name = key.Constraint,
                SchemaName = key.Schema,
                TableName = key.Table,
                Columns = JoinColumnNames(aggregate.ChildColumns),
                ReferencedSchema = aggregate.ReferencedSchema,
                ReferencedTable = aggregate.ReferencedTable,
                ReferencedColumns = JoinColumnNames(aggregate.ReferencedColumns),
                DeleteAction = aggregate.DeleteAction,
                IsEnabled = !aggregate.IsDisabled,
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
                c.name AS column_name,
                ic.key_ordinal,
                i.is_disabled
            FROM sys.tables t
            INNER JOIN sys.indexes i ON i.object_id = t.object_id
            INNER JOIN sys.index_columns ic ON ic.object_id = t.object_id AND ic.index_id = i.index_id
            INNER JOIN sys.columns c ON c.object_id = t.object_id AND c.column_id = ic.column_id
            WHERE (i.type = 2 OR i.type = 1)
              AND i.is_unique = 1
              AND i.is_primary_key = 0
            ORDER BY SCHEMA_NAME(t.schema_id), t.name, i.name, ic.key_ordinal
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var uniqueKeys = new Dictionary<(string Schema, string Table, string Constraint), UniqueKeyAggregate>(ConstraintKeyComparer.Instance);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = (reader.GetString(0), reader.GetString(1), reader.GetString(2));
            if (!uniqueKeys.TryGetValue(key, out var aggregate))
            {
                aggregate = new UniqueKeyAggregate { IsDisabled = reader.GetBoolean(5) };
                uniqueKeys[key] = aggregate;
            }
            aggregate.Columns.Add(reader.GetString(3));
        }

        foreach (var (key, aggregate) in uniqueKeys)
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Unique,
                Name = key.Constraint,
                SchemaName = key.Schema,
                TableName = key.Table,
                Columns = JoinColumnNames(aggregate.Columns),
                IsEnabled = !aggregate.IsDisabled,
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

        var checkRows = new List<(string SchemaName, string TableName, string Name, string Condition, bool IsDisabled)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                checkRows.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetBoolean(4)));
            }
        }

        foreach (var checkRow in checkRows)
        {
            var tableColumns = await LoadTableColumnNamesAsync(
                sqlConnection,
                checkRow.SchemaName,
                checkRow.TableName,
                cancellationToken);

            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Check,
                Name = checkRow.Name,
                SchemaName = checkRow.SchemaName,
                TableName = checkRow.TableName,
                Columns = CheckConstraintColumnExtractor.ExtractColumns(checkRow.Condition, tableColumns, DatabaseProviderType.SqlServer),
                CheckCondition = checkRow.Condition,
                IsEnabled = !checkRow.IsDisabled,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<IReadOnlyList<string>> LoadTableColumnNamesAsync(
        SqlConnection sqlConnection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = "SELECT c.name FROM sys.columns c INNER JOIN sys.tables t ON t.object_id = c.object_id INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = @schema AND t.name = @table ORDER BY c.column_id;";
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

    private static string JoinColumnNames(IEnumerable<string> columnNames)
    {
        return string.Join(", ", columnNames);
    }

    private sealed class ConstraintKeyComparer : IEqualityComparer<(string Schema, string Table, string Constraint)>
    {
        public static readonly ConstraintKeyComparer Instance = new();

        public bool Equals((string Schema, string Table, string Constraint) x, (string Schema, string Table, string Constraint) y)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(x.Schema, y.Schema)
                && StringComparer.OrdinalIgnoreCase.Equals(x.Table, y.Table)
                && StringComparer.OrdinalIgnoreCase.Equals(x.Constraint, y.Constraint);
        }

        public int GetHashCode((string Schema, string Table, string Constraint) obj)
        {
            return HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Schema),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Table),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Constraint));
        }
    }

    private sealed class ForeignKeyAggregate
    {
        public List<string> ChildColumns { get; } = [];
        public List<string> ReferencedColumns { get; } = [];
        public string? ReferencedSchema { get; init; }
        public string? ReferencedTable { get; init; }
        public string? DeleteAction { get; init; }
        public bool IsDisabled { get; init; }
    }

    private sealed class UniqueKeyAggregate
    {
        public List<string> Columns { get; } = [];
        public bool IsDisabled { get; init; }
    }
}
