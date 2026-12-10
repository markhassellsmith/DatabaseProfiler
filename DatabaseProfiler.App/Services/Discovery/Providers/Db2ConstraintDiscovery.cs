using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using IBM.Data.Db2;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class Db2ConstraintDiscovery
{
    public static async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var connectionString = Db2MetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new DB2Connection(connectionString);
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
        DB2Connection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.TABSCHEMA,
                t.TABNAME,
                c.CONSTNAME,
                LISTAGG(col.COLNAME, ', ') WITHIN GROUP (ORDER BY col.COLNO) AS column_names
            FROM SYSCAT.CONSTRAINTS c
            INNER JOIN SYSCAT.TABLES t
                ON t.TABID = c.TABID
            INNER JOIN SYSCAT.COLUSE col
                ON col.CONSTID = c.CONSTID
            WHERE c.CONSTTYPE = 'P'
            GROUP BY t.TABSCHEMA, t.TABNAME, c.CONSTNAME
            ORDER BY t.TABSCHEMA, t.TABNAME, c.CONSTNAME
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
        DB2Connection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                fk_t.TABSCHEMA AS child_schema,
                fk_t.TABNAME AS child_table,
                fk.CONSTNAME,
                LISTAGG(fk_col.COLNAME, ', ') WITHIN GROUP (ORDER BY fk_col.COLNO) AS child_columns,
                pk_t.TABSCHEMA AS referenced_schema,
                pk_t.TABNAME AS referenced_table,
                LISTAGG(pk_col.COLNAME, ', ') WITHIN GROUP (ORDER BY pk_col.COLNO) AS referenced_columns,
                CASE fk.DELETERULE
                    WHEN 'R' THEN 'RESTRICT'
                    WHEN 'C' THEN 'CASCADE'
                    WHEN 'S' THEN 'SET_NULL'
                    WHEN 'N' THEN 'NO_ACTION'
                    ELSE 'RESTRICT'
                END AS delete_rule
            FROM SYSCAT.CONSTRAINTS fk
            INNER JOIN SYSCAT.TABLES fk_t
                ON fk_t.TABID = fk.TABID
            INNER JOIN SYSCAT.CONSTRAINTS pk
                ON pk.CONSTID = fk.REFCONSTRAINTID
            INNER JOIN SYSCAT.TABLES pk_t
                ON pk_t.TABID = pk.TABID
            INNER JOIN SYSCAT.COLUSE fk_col
                ON fk_col.CONSTID = fk.CONSTID
            INNER JOIN SYSCAT.COLUSE pk_col
                ON pk_col.CONSTID = pk.CONSTID
               AND pk_col.COLNO = fk_col.COLNO
            WHERE fk.CONSTTYPE = 'F'
            GROUP BY fk_t.TABSCHEMA, fk_t.TABNAME, fk.CONSTNAME,
                     pk_t.TABSCHEMA, pk_t.TABNAME, fk.DELETERULE
            ORDER BY fk_t.TABSCHEMA, fk_t.TABNAME, fk.CONSTNAME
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
        DB2Connection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.TABSCHEMA,
                t.TABNAME,
                c.CONSTNAME,
                LISTAGG(col.COLNAME, ', ') WITHIN GROUP (ORDER BY col.COLNO) AS column_names
            FROM SYSCAT.CONSTRAINTS c
            INNER JOIN SYSCAT.TABLES t
                ON t.TABID = c.TABID
            INNER JOIN SYSCAT.COLUSE col
                ON col.CONSTID = c.CONSTID
            WHERE c.CONSTTYPE = 'U'
            GROUP BY t.TABSCHEMA, t.TABNAME, c.CONSTNAME
            ORDER BY t.TABSCHEMA, t.TABNAME, c.CONSTNAME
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
        DB2Connection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.TABSCHEMA,
                t.TABNAME,
                c.CONSTNAME,
                c.TEXT AS check_condition
            FROM SYSCAT.CONSTRAINTS c
            INNER JOIN SYSCAT.TABLES t
                ON t.TABID = c.TABID
            WHERE c.CONSTTYPE = 'K'
            ORDER BY t.TABSCHEMA, t.TABNAME, c.CONSTNAME
            """;

        var checkRows = new List<(string SchemaName, string TableName, string Name, string Condition)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                checkRows.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? string.Empty : reader.GetString(3)));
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
                Columns = CheckConstraintColumnExtractor.ExtractColumns(checkRow.Condition, tableColumns, DatabaseProviderType.IBMDb2),
                CheckCondition = checkRow.Condition,
                IsEnabled = true,
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<IReadOnlyList<string>> LoadTableColumnNamesAsync(
        DB2Connection sqlConnection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = "SELECT COLNAME FROM SYSCAT.COLUMNS WHERE TABSCHEMA = @schema AND TABNAME = @table ORDER BY COLNO;";
        command.Parameters.Add(new DB2Parameter("@schema", schemaName));
        command.Parameters.Add(new DB2Parameter("@table", tableName));

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static async Task<List<ConstraintModel>> LoadNotNullConstraintsAsync(
        DB2Connection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.TABSCHEMA,
                t.TABNAME,
                c.COLNAME,
                CONCAT(CONCAT('NN_', t.TABNAME), CONCAT('_', c.COLNAME)) AS constraint_name
            FROM SYSCAT.COLUMNS c
            INNER JOIN SYSCAT.TABLES t
                ON t.TABID = c.TABID
            WHERE c.NULLS = 'N'
            ORDER BY t.TABSCHEMA, t.TABNAME, c.COLNAME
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

