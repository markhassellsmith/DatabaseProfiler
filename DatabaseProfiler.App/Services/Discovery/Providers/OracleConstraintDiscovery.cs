using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Oracle.ManagedDataAccess.Client;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class OracleConstraintDiscovery
{
    private const string ExcludedSystemOwners = "'SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS'";

    public static async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var connectionString = OracleMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new OracleConnection(connectionString);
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
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                ac.owner,
                ac.table_name,
                ac.constraint_name,
                LISTAGG(acc.column_name, ', ') WITHIN GROUP (ORDER BY acc.position) AS column_names
            FROM all_constraints ac
            INNER JOIN all_cons_columns acc
                ON acc.owner = ac.owner
               AND acc.constraint_name = ac.constraint_name
               AND acc.table_name = ac.table_name
            WHERE ac.constraint_type = 'P'
              AND ac.owner NOT IN ({ExcludedSystemOwners})
            GROUP BY ac.owner, ac.table_name, ac.constraint_name
            ORDER BY ac.owner, ac.table_name, ac.constraint_name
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
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                fk.owner,
                fk.table_name,
                fk.constraint_name,
                LISTAGG(fk_cols.column_name, ', ') WITHIN GROUP (ORDER BY fk_cols.position) AS child_columns,
                pk.owner AS referenced_owner,
                pk.table_name AS referenced_table,
                LISTAGG(pk_cols.column_name, ', ') WITHIN GROUP (ORDER BY pk_cols.position) AS referenced_columns,
                fk.delete_rule,
                fk.status,
                fk.validated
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
            WHERE fk.constraint_type = 'R'
              AND fk.owner NOT IN ({ExcludedSystemOwners})
              AND pk.owner NOT IN ({ExcludedSystemOwners})
            GROUP BY
                fk.owner, fk.table_name, fk.constraint_name,
                pk.owner, pk.table_name,
                fk.delete_rule, fk.status, fk.validated
            ORDER BY fk.owner, fk.table_name, fk.constraint_name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var status = reader.GetString(8);
            var validated = reader.GetString(9);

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
                IsEnabled = status.Equals("ENABLED", StringComparison.OrdinalIgnoreCase),
                IsValidated = validated.Equals("VALIDATED", StringComparison.OrdinalIgnoreCase)
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadUniqueConstraintsAsync(
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                ac.owner,
                ac.table_name,
                ac.constraint_name,
                LISTAGG(acc.column_name, ', ') WITHIN GROUP (ORDER BY acc.position) AS column_names,
                ac.status
            FROM all_constraints ac
            INNER JOIN all_cons_columns acc
                ON acc.owner = ac.owner
               AND acc.constraint_name = ac.constraint_name
               AND acc.table_name = ac.table_name
            WHERE ac.constraint_type = 'U'
              AND ac.owner NOT IN ({ExcludedSystemOwners})
            GROUP BY ac.owner, ac.table_name, ac.constraint_name, ac.status
            ORDER BY ac.owner, ac.table_name, ac.constraint_name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var status = reader.GetString(4);

            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Unique,
                Name = reader.GetString(2),
                SchemaName = reader.GetString(0),
                TableName = reader.GetString(1),
                Columns = reader.GetString(3),
                IsEnabled = status.Equals("ENABLED", StringComparison.OrdinalIgnoreCase),
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<List<ConstraintModel>> LoadCheckConstraintsAsync(
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                ac.owner,
                ac.table_name,
                ac.constraint_name,
                ac.search_condition,
                ac.status
            FROM all_constraints ac
            WHERE ac.constraint_type = 'C'
              AND ac.owner NOT IN ({ExcludedSystemOwners})
              AND ac.constraint_name NOT LIKE 'SYS_%'
            ORDER BY ac.owner, ac.table_name, ac.constraint_name
            """;

        var checkRows = new List<(string SchemaName, string TableName, string Name, string Condition, string Status)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                checkRows.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    reader.GetString(4)));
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
                Columns = CheckConstraintColumnExtractor.ExtractColumns(checkRow.Condition, tableColumns, DatabaseProviderType.Oracle),
                CheckCondition = checkRow.Condition,
                IsEnabled = checkRow.Status.Equals("ENABLED", StringComparison.OrdinalIgnoreCase),
                IsValidated = true
            });
        }

        return constraints;
    }

    private static async Task<IReadOnlyList<string>> LoadTableColumnNamesAsync(
        OracleConnection sqlConnection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = "SELECT column_name FROM all_tab_columns WHERE owner = :schema AND table_name = :table ORDER BY column_id";
        command.Parameters.Add(new OracleParameter(":schema", schemaName));
        command.Parameters.Add(new OracleParameter(":table", tableName));

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static async Task<List<ConstraintModel>> LoadNotNullConstraintsAsync(
        OracleConnection sqlConnection,
        CancellationToken cancellationToken)
    {
        var constraints = new List<ConstraintModel>();

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                atc.owner,
                atc.table_name,
                atc.column_name
            FROM all_tab_columns atc
            WHERE atc.nullable = 'N'
              AND atc.owner NOT IN ({ExcludedSystemOwners})
            ORDER BY atc.owner, atc.table_name, atc.column_name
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
