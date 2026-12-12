using System.Text;
using System.Text.RegularExpressions;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Data.Sqlite;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

public sealed class SqliteMetadataProvider : IDatabaseMetadataProvider
{
    public DatabaseProviderType ProviderType => DatabaseProviderType.Sqlite;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (connection.AuthenticationMethod != AuthenticationMethod.WindowsTrustedPassThrough)
        {
            throw new InvalidOperationException("SQLite is a file-based provider and does not use user name/password authentication.");
        }

        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            await using var command = sqliteConnection.CreateCommand();
            command.CommandText = "SELECT 1;";
            await command.ExecuteScalarAsync(cancellationToken);
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException(FormatSqliteConnectError(ex), ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException(FormatSqliteConnectError(ex), ex);
        }
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        await CanConnectAsync(connection, cancellationToken);

        var fileName = SqliteConnectionBuilder.GetDisplayDatabaseName(ResolveFilePath(connection));
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new DatabaseMetadataProviderException(
                "The SQLite database filename could not be determined.",
                new InvalidOperationException("SQLite ServerName did not contain a filename."));
        }

        return [fileName];
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            var tables = new List<SchemaTableModel>();

            await using (var command = sqliteConnection.CreateCommand())
            {
                command.CommandText = "SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name COLLATE NOCASE;";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    var tableName = reader.GetString(0);
                    var columnCount = await CountColumnsAsync(sqliteConnection, tableName, cancellationToken);
                    var rowCount = await CountRowsAsync(sqliteConnection, tableName, cancellationToken);
                    var primaryKey = await HasPrimaryKeyAsync(sqliteConnection, tableName, cancellationToken);

                    tables.Add(new SchemaTableModel
                    {
                        Name = tableName,
                        SchemaName = string.Empty,
                        ColumnCount = columnCount,
                        RowCount = rowCount,
                        RowCountIsExact = true,
                        HasPrimaryKey = primaryKey
                    });
                }
            }

            return tables;
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException("SQLite table discovery failed.", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(ConnectionSessionModel connection, string databaseName, string schemaName, string tableName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            await using var command = sqliteConnection.CreateCommand();
            command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";

            var columns = new List<SchemaColumnModel>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var ordinal = reader.GetInt32(0);
                var name = reader.GetString(1);
                var dataType = reader.IsDBNull(2) ? "" : reader.GetString(2);
                var notNull = reader.GetInt32(3) == 1;
                var defaultValue = reader.IsDBNull(4) ? null : reader.GetString(4);
                var primaryKeyOrdinal = reader.GetInt32(5);
                var isPrimaryKey = primaryKeyOrdinal > 0;

                var parsedType = ParseDeclaredType(dataType);

                columns.Add(new SchemaColumnModel
                {
                    Ordinal = ordinal,
                    Name = name,
                    TableName = tableName,
                    SchemaName = null,
                    DataType = parsedType.DataType,
                    MaxLength = parsedType.MaxLength,
                    PrecisionValue = parsedType.Precision,
                    ScaleValue = parsedType.Scale,
                    LengthDisplay = parsedType.LengthDisplay,
                    LengthSortValue = parsedType.LengthSortValue,
                    IsNullable = !notNull && !isPrimaryKey,
                    DefaultValue = defaultValue,
                    IsPrimaryKey = isPrimaryKey,
                    IsIdentity = isPrimaryKey && IsIntegerPrimaryKey(sqliteConnection, tableName, name),
                    IsForeignKey = await IsForeignKeyAsync(sqliteConnection, tableName, name, cancellationToken)
                });
            }

            return columns;
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException($"SQLite column discovery failed for '{tableName}'.", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);

        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            var views = await LoadObjectEntriesAsync(sqliteConnection, "view", cancellationToken);
            var objectLevelTriggers = await LoadTriggersAsync(sqliteConnection, cancellationToken);

            return new SchemaBrowserViewModel
            {
                ServerName = connection.ServerName,
                DatabaseName = databaseName,
                TableCount = tables.Count,
                Tables = tables,
                ViewCount = views.Count,
                Views = views,
                FunctionCount = 0,
                Functions = [],
                StoredProcedureCount = 0,
                StoredProcedures = [],
                UserDefinedTypeCount = 0,
                UserDefinedTypes = [],
                ObjectLevelTriggerCount = objectLevelTriggers.Count,
                ObjectLevelTriggers = objectLevelTriggers,
                DatabaseLevelTriggerCount = 0,
                DatabaseLevelTriggers = [],
                ServerLevelTriggerCount = 0,
                ServerLevelTriggers = []
            };
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException("SQLite object discovery failed.", ex);
        }
    }

    public Task<string?> DiscoverObjectScriptAsync(ConnectionSessionModel connection, string databaseName, string objectKind, string objectSchemaName, string objectName, CancellationToken cancellationToken)
    {
        return DiscoverObjectScriptAsync(
            connection,
            databaseName,
            objectKind,
            objectSchemaName,
            objectName,
            ScriptDialectOption.UseCurrentlySelectedProvider,
            cancellationToken);
    }

    public async Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        ScriptDialectOption scriptDialect,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);

            if (objectKind.Equals("Table", StringComparison.OrdinalIgnoreCase))
            {
                return scriptDialect is ScriptDialectOption.UseCurrentlySelectedProvider or ScriptDialectOption.Sqlite
                    ? await LoadNativeSqlAsync(sqliteConnection, "table", objectName, cancellationToken)
                    : await ReconstructTableScriptAsync(sqliteConnection, objectName, cancellationToken);
            }

            await using var command = sqliteConnection.CreateCommand();
            command.CommandText = "SELECT sql FROM sqlite_schema WHERE type = @type AND name = @name LIMIT 1;";
            command.Parameters.AddWithValue("@type", objectKind switch
            {
                var kind when kind.Equals("View", StringComparison.OrdinalIgnoreCase) => "view",
                var kind when kind.Equals("Trigger", StringComparison.OrdinalIgnoreCase) => "trigger",
                var kind when kind.Equals("Index", StringComparison.OrdinalIgnoreCase) => "index",
                _ => ""
            });
            command.Parameters.AddWithValue("@name", objectName);

            var result = await command.ExecuteScalarAsync(cancellationToken);
            if (result is not string sql || string.IsNullOrWhiteSpace(sql))
            {
                return null;
            }

            var trimmedSql = sql.TrimEnd();
            return trimmedSql.EndsWith(';') ? trimmedSql : trimmedSql + ";";
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException($"SQLite script discovery failed for '{objectName}'.", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            var relationships = new List<RelationshipModel>();

            await using var tableCommand = sqliteConnection.CreateCommand();
            tableCommand.CommandText = "SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name COLLATE NOCASE;";
            await using var tableReader = await tableCommand.ExecuteReaderAsync(cancellationToken);

            var tableNames = new List<string>();
            while (await tableReader.ReadAsync(cancellationToken))
            {
                tableNames.Add(tableReader.GetString(0));
            }

            foreach (var childTable in tableNames)
            {
                await using var foreignKeyCommand = sqliteConnection.CreateCommand();
                foreignKeyCommand.CommandText = $"PRAGMA foreign_key_list({QuoteIdentifier(childTable)});";
                await using var foreignKeyReader = await foreignKeyCommand.ExecuteReaderAsync(cancellationToken);

                while (await foreignKeyReader.ReadAsync(cancellationToken))
                {
                    var id = foreignKeyReader.GetInt32(0);
                    var fromColumn = foreignKeyReader.IsDBNull(3) ? "" : foreignKeyReader.GetString(3);
                    var parentTable = foreignKeyReader.IsDBNull(2) ? "" : foreignKeyReader.GetString(2);
                    var toColumn = foreignKeyReader.IsDBNull(4) ? "" : foreignKeyReader.GetString(4);
                    var onUpdate = foreignKeyReader.IsDBNull(5) ? "NO ACTION" : foreignKeyReader.GetString(5);
                    var onDelete = foreignKeyReader.IsDBNull(6) ? "NO ACTION" : foreignKeyReader.GetString(6);

                    relationships.Add(new RelationshipModel
                    {
                        Type = RelationshipType.Explicit,
                        Confidence = ConfidenceLevel.NotApplicable,
                        ConstraintName = $"FK_{childTable}_{id}",
                        ParentSchema = string.Empty,
                        ParentTable = parentTable,
                        ParentColumn = toColumn,
                        ChildSchema = string.Empty,
                        ChildTable = childTable,
                        ChildColumn = fromColumn,
                        DeleteAction = NormalizeAction(onDelete),
                        UpdateAction = NormalizeAction(onUpdate),
                        IsEnabled = true,
                        IsTrusted = true,
                        IsIndexed = await IsColumnIndexedAsync(sqliteConnection, childTable, fromColumn, cancellationToken),
                        Cardinality = "Many-to-One"
                    });
                }
            }

            return new RelationshipBrowserViewModel { Relationships = relationships };
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException("SQLite relationship discovery failed.", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            var constraints = new List<ConstraintModel>();

            await using var tableCommand = sqliteConnection.CreateCommand();
            tableCommand.CommandText = "SELECT name, sql FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name COLLATE NOCASE;";
            await using var tableReader = await tableCommand.ExecuteReaderAsync(cancellationToken);

            while (await tableReader.ReadAsync(cancellationToken))
            {
                var tableName = tableReader.GetString(0);
                var tableSql = tableReader.IsDBNull(1) ? null : tableReader.GetString(1);

                await using var columnCommand = sqliteConnection.CreateCommand();
                columnCommand.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";
                await using var columnReader = await columnCommand.ExecuteReaderAsync(cancellationToken);

                var primaryKeyColumns = new List<string>();
                while (await columnReader.ReadAsync(cancellationToken))
                {
                    var columnName = columnReader.GetString(1);
                    var notNull = columnReader.GetInt32(3) == 1;
                    var primaryKeyOrdinal = columnReader.GetInt32(5);
                    if (primaryKeyOrdinal > 0)
                    {
                        primaryKeyColumns.Add(columnName);
                    }

                    if (notNull)
                    {
                        constraints.Add(new ConstraintModel
                        {
                            Type = ConstraintType.NotNull,
                            Name = $"NN_{tableName}_{columnName}",
                            SchemaName = string.Empty,
                            TableName = tableName,
                            Columns = columnName,
                            IsEnabled = true,
                            IsValidated = true
                        });
                    }
                }

                if (primaryKeyColumns.Count > 0)
                {
                    constraints.Add(new ConstraintModel
                    {
                        Type = ConstraintType.PrimaryKey,
                        Name = $"PK_{tableName}",
                        SchemaName = string.Empty,
                        TableName = tableName,
                        Columns = string.Join(", ", primaryKeyColumns),
                        IsEnabled = true,
                        IsValidated = true
                    });
                }

                await AddUniqueConstraintsAsync(sqliteConnection, tableName, constraints, cancellationToken);
                await AddForeignKeyConstraintsAsync(sqliteConnection, tableName, constraints, cancellationToken);

                var tableColumnNames = await LoadTableColumnNamesAsync(sqliteConnection, tableName, cancellationToken);
                await AddCheckConstraintsAsync(tableName, tableSql, tableColumnNames, constraints);
            }

            return new ConstraintBrowserViewModel
            {
                ServerName = connection.ServerName,
                DatabaseName = databaseName,
                Constraints = constraints
            };
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException("SQLite constraint discovery failed.", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            await using var sqliteConnection = await OpenConnectionAsync(connection, cancellationToken);
            return await LoadTriggersAsync(sqliteConnection, cancellationToken);
        }
        catch (SqliteException ex)
        {
            throw new DatabaseMetadataProviderException("Trigger discovery failed.", ex);
        }
    }

    private static async Task<IReadOnlyList<SchemaTriggerModel>> LoadTriggersAsync(
        SqliteConnection sqliteConnection,
        CancellationToken cancellationToken)
    {
        var triggers = new List<SchemaTriggerModel>();

        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = """
            SELECT name, tbl_name, sql
            FROM sqlite_schema
            WHERE type = 'trigger'
              AND name NOT LIKE 'sqlite_%'
            ORDER BY name COLLATE NOCASE;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var triggerName = reader.GetString(0);
            var tableName = reader.IsDBNull(1) ? null : reader.GetString(1);
            var definition = reader.IsDBNull(2) ? null : reader.GetString(2);

            triggers.Add(new SchemaTriggerModel
            {
                SchemaName = string.Empty,
                Name = triggerName,
                TableName = tableName,
                TriggerEvent = ExtractSqliteTriggerEvents(definition),
                TriggerTiming = ExtractSqliteTriggerTiming(definition),
                TriggerLevel = "ROW",
                IsEnabled = true,
                Definition = definition,
                TriggerScope = "Object"
            });
        }

        return triggers;
    }

    private static string? ExtractSqliteTriggerTiming(string? triggerSql)
    {
        if (string.IsNullOrWhiteSpace(triggerSql))
        {
            return null;
        }

        var timingMatch = Regex.Match(triggerSql, @"\b(BEFORE|AFTER|INSTEAD\s+OF)\b", RegexOptions.IgnoreCase);
        if (!timingMatch.Success)
        {
            return null;
        }

        return timingMatch.Groups[1].Value.ToUpperInvariant().Replace("  ", " ", StringComparison.Ordinal);
    }

    private static string? ExtractSqliteTriggerEvents(string? triggerSql)
    {
        if (string.IsNullOrWhiteSpace(triggerSql))
        {
            return null;
        }

        var eventMatches = Regex.Matches(triggerSql, @"\b(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase);
        if (eventMatches.Count == 0)
        {
            return null;
        }

        var orderedEvents = new[] { "INSERT", "UPDATE", "DELETE" }
            .Where(eventName => eventMatches.Any(match => string.Equals(match.Value, eventName, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        return orderedEvents.Length == 0 ? null : string.Join(", ", orderedEvents);
    }

    internal static async Task<SqliteConnection> OpenConnectionAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var filePath = ResolveFilePath(connection);
        var sqliteConnection = new SqliteConnection(SqliteConnectionBuilder.BuildConnectionString(filePath));
        await sqliteConnection.OpenAsync(cancellationToken);
        return sqliteConnection;
    }

    private static string ResolveFilePath(ConnectionSessionModel connection)
    {
        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("SQLite database file path is required.");
        }

        return connection.ServerName;
    }

    private static string FormatSqliteConnectError(Exception ex)
    {
        if (ex is InvalidOperationException)
        {
            return ex.Message;
        }

        return $"Could not connect to the SQLite database: {ex.Message}";
    }

    private static async Task<int> CountColumnsAsync(SqliteConnection sqliteConnection, string tableName, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var count = 0;
        while (await reader.ReadAsync(cancellationToken)) count++;
        return count;
    }

    private static async Task<long> CountRowsAsync(SqliteConnection sqliteConnection, string tableName, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {QuoteIdentifier(tableName)};";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is long value ? value : Convert.ToInt64(result);
    }

    private static async Task<bool> HasPrimaryKeyAsync(SqliteConnection sqliteConnection, string tableName, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (reader.GetInt32(5) > 0) return true;
        }
        return false;
    }

    private static bool IsIntegerPrimaryKey(SqliteConnection sqliteConnection, string tableName, string columnName)
    {
        using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase)
                && reader.GetInt32(5) == 1
                && string.Equals(reader.IsDBNull(2) ? "" : reader.GetString(2), "INTEGER", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static async Task<bool> IsForeignKeyAsync(SqliteConnection sqliteConnection, string tableName, string columnName, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA foreign_key_list({QuoteIdentifier(tableName)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(3) && string.Equals(reader.GetString(3), columnName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static async Task<bool> IsColumnIndexedAsync(SqliteConnection sqliteConnection, string tableName, string columnName, CancellationToken cancellationToken)
    {
        await using var indexListCommand = sqliteConnection.CreateCommand();
        indexListCommand.CommandText = $"PRAGMA index_list({QuoteIdentifier(tableName)});";
        await using var indexListReader = await indexListCommand.ExecuteReaderAsync(cancellationToken);

        while (await indexListReader.ReadAsync(cancellationToken))
        {
            var indexName = indexListReader.GetString(1);
            await using var indexCommand = sqliteConnection.CreateCommand();
            indexCommand.CommandText = $"PRAGMA index_info({QuoteIdentifier(indexName)});";
            await using var indexReader = await indexCommand.ExecuteReaderAsync(cancellationToken);
            while (await indexReader.ReadAsync(cancellationToken))
            {
                if (!indexReader.IsDBNull(2) && string.Equals(indexReader.GetString(2), columnName, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        return false;
    }

    private static async Task<IReadOnlyList<SchemaObjectEntryModel>> LoadObjectEntriesAsync(SqliteConnection sqliteConnection, string objectType, CancellationToken cancellationToken)
    {
        var objects = new List<SchemaObjectEntryModel>();
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_schema WHERE type = @type AND name NOT LIKE 'sqlite_%' ORDER BY name COLLATE NOCASE;";
        command.Parameters.AddWithValue("@type", objectType);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            objects.Add(new SchemaObjectEntryModel { Name = reader.GetString(0), SchemaName = string.Empty, ScriptAvailable = objectType is "view" or "trigger" });
        }
        return objects;
    }

    private static async Task<string?> LoadNativeSqlAsync(SqliteConnection sqliteConnection, string objectType, string objectName, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_schema WHERE type = @type AND name = @name LIMIT 1;";
        command.Parameters.AddWithValue("@type", objectType);
        command.Parameters.AddWithValue("@name", objectName);

        var result = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (string.IsNullOrWhiteSpace(result)) return null;

        var trimmed = result.TrimEnd();
        return trimmed.EndsWith(';') ? trimmed : trimmed + ";";
    }

    private static async Task<string> ReconstructTableScriptAsync(SqliteConnection sqliteConnection, string tableName, CancellationToken cancellationToken)
    {
        var columns = new List<(string Name, string Type, bool NotNull, string? Default, int PkOrdinal)>();
        await using (var columnCommand = sqliteConnection.CreateCommand())
        {
            columnCommand.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";
            await using var reader = await columnCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add((reader.GetString(1), reader.IsDBNull(2) ? "" : reader.GetString(2), reader.GetInt32(3) == 1, reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetInt32(5)));
            }
        }

        var sql = new StringBuilder();
        sql.Append("-- Reconstructed from live SQLite schema metadata (SQL-92/ANSI-oriented subset).\n");
        sql.Append($"CREATE TABLE {QuoteIdentifier(tableName)} (\n");

        var columnLines = new List<string>();
        foreach (var column in columns)
        {
            var line = $"    {QuoteIdentifier(column.Name)} {MapToAnsiType(column.Type)}";
            if (column.NotNull || column.PkOrdinal > 0) line += " NOT NULL";
            if (!string.IsNullOrWhiteSpace(column.Default)) line += $" DEFAULT {NormalizeDefault(column.Default)}";
            columnLines.Add(line);
        }

        var primaryKeyColumns = columns.Where(c => c.PkOrdinal > 0).OrderBy(c => c.PkOrdinal).Select(c => c.Name).ToList();
        if (primaryKeyColumns.Count > 0)
        {
            columnLines.Add($"    PRIMARY KEY ({string.Join(", ", primaryKeyColumns.Select(QuoteIdentifier))})");
        }

        await using (var foreignKeyCommand = sqliteConnection.CreateCommand())
        {
            foreignKeyCommand.CommandText = $"PRAGMA foreign_key_list({QuoteIdentifier(tableName)});";
            await using var reader = await foreignKeyCommand.ExecuteReaderAsync(cancellationToken);
            var foreignKeys = new Dictionary<int, ForeignKeyDraft>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetInt32(0);
                var sequence = reader.GetInt32(1);
                var parentTable = reader.GetString(2);
                var fromColumn = reader.GetString(3);
                var toColumn = reader.IsDBNull(4) ? "" : reader.GetString(4);
                var onUpdate = reader.IsDBNull(5) ? "NO ACTION" : reader.GetString(5);
                var onDelete = reader.IsDBNull(6) ? "NO ACTION" : reader.GetString(6);

                if (!foreignKeys.TryGetValue(id, out var draft))
                {
                    draft = new ForeignKeyDraft(parentTable, onDelete, onUpdate);
                    foreignKeys[id] = draft;
                }
                draft.Columns.Add(fromColumn);
                draft.ParentColumns.Add(toColumn);
            }

            foreach (var (id, foreignKey) in foreignKeys.OrderBy(pair => pair.Key))
            {
                var line = $"    CONSTRAINT FK_{tableName}_{id} FOREIGN KEY ({string.Join(", ", foreignKey.Columns.Select(QuoteIdentifier))}) REFERENCES {QuoteIdentifier(foreignKey.ParentTable)} ({string.Join(", ", foreignKey.ParentColumns.Select(QuoteIdentifier))})";
                if (!NormalizeAction(foreignKey.OnDelete).Equals("NO ACTION", StringComparison.OrdinalIgnoreCase)) line += $" ON DELETE {NormalizeAction(foreignKey.OnDelete)}";
                if (!NormalizeAction(foreignKey.OnUpdate).Equals("NO ACTION", StringComparison.OrdinalIgnoreCase)) line += $" ON UPDATE {NormalizeAction(foreignKey.OnUpdate)}";
                columnLines.Add(line);
            }
        }

        sql.AppendJoin(",\n", columnLines);
        sql.Append("\n);");

        await using (var indexCommand = sqliteConnection.CreateCommand())
        {
            indexCommand.CommandText = $"PRAGMA index_list({QuoteIdentifier(tableName)});";
            await using var reader = await indexCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var origin = reader.IsDBNull(3) ? "" : reader.GetString(3);
                var unique = reader.GetInt32(2) == 1;
                var indexName = reader.GetString(1);
                if (origin.Equals("pk", StringComparison.OrdinalIgnoreCase)) continue;

                await using var indexSqlCommand = sqliteConnection.CreateCommand();
                indexSqlCommand.CommandText = "SELECT sql FROM sqlite_schema WHERE type = 'index' AND name = @name LIMIT 1;";
                indexSqlCommand.Parameters.AddWithValue("@name", indexName);
                var storedSql = await indexSqlCommand.ExecuteScalarAsync(cancellationToken) as string;

                if (!string.IsNullOrWhiteSpace(storedSql))
                {
                    sql.Append('\n');
                    sql.Append(storedSql.TrimEnd());
                    if (!storedSql.TrimEnd().EndsWith(';')) sql.Append(';');
                }
                else if (unique)
                {
                    var indexColumns = await LoadIndexColumnsAsync(sqliteConnection, indexName, cancellationToken);
                    if (indexColumns.Count > 0)
                    {
                        sql.Append("\nCREATE UNIQUE INDEX ");
                        sql.Append(QuoteIdentifier(indexName));
                        sql.Append(" ON ");
                        sql.Append(QuoteIdentifier(tableName));
                        sql.Append(" (");
                        sql.AppendJoin(", ", indexColumns.Select(QuoteIdentifier));
                        sql.Append(");");
                    }
                }
            }
        }

        return sql.ToString();
    }

    private static async Task<IReadOnlyList<string>> LoadIndexColumnsAsync(SqliteConnection sqliteConnection, string indexName, CancellationToken cancellationToken)
    {
        var columns = new List<string>();
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA index_info({QuoteIdentifier(indexName)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(2)) columns.Add(reader.GetString(2));
        }
        return columns;
    }

    private static async Task AddUniqueConstraintsAsync(SqliteConnection sqliteConnection, string tableName, List<ConstraintModel> constraints, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA index_list({QuoteIdentifier(tableName)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (reader.GetInt32(2) != 1) continue;
            var indexName = reader.GetString(1);
            var origin = reader.IsDBNull(3) ? "" : reader.GetString(3);
            if (origin.Equals("pk", StringComparison.OrdinalIgnoreCase)) continue;

            var columns = await LoadIndexColumnsAsync(sqliteConnection, indexName, cancellationToken);
            if (columns.Count > 0)
            {
                constraints.Add(new ConstraintModel
                {
                    Type = ConstraintType.Unique,
                    Name = indexName,
                    SchemaName = string.Empty,
                    TableName = tableName,
                    Columns = string.Join(", ", columns),
                    IsEnabled = true,
                    IsValidated = true
                });
            }
        }
    }

    private static async Task AddForeignKeyConstraintsAsync(SqliteConnection sqliteConnection, string tableName, List<ConstraintModel> constraints, CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA foreign_key_list({QuoteIdentifier(tableName)});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var foreignKeys = new Dictionary<int, ForeignKeyDraft>();

        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetInt32(0);
            var parentTable = reader.GetString(2);
            var fromColumn = reader.GetString(3);
            var toColumn = reader.IsDBNull(4) ? "" : reader.GetString(4);
            var onDelete = reader.IsDBNull(6) ? "NO ACTION" : reader.GetString(6);

            if (!foreignKeys.TryGetValue(id, out var draft))
            {
                draft = new ForeignKeyDraft(parentTable, onDelete, "NO ACTION");
                foreignKeys[id] = draft;
            }
            draft.Columns.Add(fromColumn);
            draft.ParentColumns.Add(toColumn);
        }

        foreach (var (id, foreignKey) in foreignKeys.OrderBy(pair => pair.Key))
        {
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.ForeignKey,
                Name = $"FK_{tableName}_{id}",
                SchemaName = string.Empty,
                TableName = tableName,
                Columns = string.Join(", ", foreignKey.Columns),
                ReferencedSchema = string.Empty,
                ReferencedTable = foreignKey.ParentTable,
                ReferencedColumns = string.Join(", ", foreignKey.ParentColumns),
                DeleteAction = NormalizeAction(foreignKey.OnDelete),
                IsEnabled = true,
                IsValidated = true
            });
        }
    }

    private static Task AddCheckConstraintsAsync(
        string tableName,
        string? tableSql,
        IReadOnlyCollection<string> tableColumnNames,
        List<ConstraintModel> constraints)
    {
        if (string.IsNullOrWhiteSpace(tableSql)) return Task.CompletedTask;

        foreach (Match match in Regex.Matches(tableSql, @"CHECK\s*\((?<condition>[^)]+)\)", RegexOptions.IgnoreCase))
        {
            var condition = match.Groups["condition"].Value.Trim();
            constraints.Add(new ConstraintModel
            {
                Type = ConstraintType.Check,
                Name = $"CK_{tableName}_{constraints.Count(c => c.Type == ConstraintType.Check) + 1}",
                SchemaName = string.Empty,
                TableName = tableName,
                Columns = CheckConstraintColumnExtractor.ExtractColumns(condition, tableColumnNames, DatabaseProviderType.Sqlite),
                CheckCondition = condition,
                IsEnabled = true,
                IsValidated = true
            });
        }

        return Task.CompletedTask;
    }

    private static async Task<IReadOnlyList<string>> LoadTableColumnNamesAsync(
        SqliteConnection sqliteConnection,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = sqliteConnection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)});";

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static string MapToAnsiType(string sqliteType)
    {
        var normalized = sqliteType.Trim().ToUpperInvariant();
        var lengthMatch = Regex.Match(normalized, @"\((?<length>\d+(?:\s*,\s*\d+)?)\)$", RegexOptions.CultureInvariant);
        var baseType = lengthMatch.Success ? normalized[..lengthMatch.Index].Trim() : normalized;
        var length = lengthMatch.Success ? lengthMatch.Groups["length"].Value.Replace(" ", string.Empty, StringComparison.Ordinal) : string.Empty;

        if (baseType.Contains("INT", StringComparison.Ordinal)) return "INTEGER";
        if (baseType is "CHAR" or "NCHAR") return WithAnsiLength("CHAR", length);
        if (baseType is "VARCHAR" or "NVARCHAR" or "CHARACTER VARYING") return WithAnsiLength("VARCHAR", length);
        if (baseType.Contains("CLOB", StringComparison.Ordinal) || baseType.Contains("TEXT", StringComparison.Ordinal)) return "CLOB";
        if (baseType.Contains("BLOB", StringComparison.Ordinal)) return "BLOB";
        if (baseType.Contains("REAL", StringComparison.Ordinal) || baseType.Contains("FLOA", StringComparison.Ordinal) || baseType.Contains("DOUB", StringComparison.Ordinal)) return "DOUBLE PRECISION";
        if (baseType.Contains("NUM", StringComparison.Ordinal) || baseType.Contains("DEC", StringComparison.Ordinal)) return WithAnsiLength("DECIMAL", length);
        if (baseType.Contains("DATE", StringComparison.Ordinal) || baseType.Contains("TIME", StringComparison.Ordinal)) return "TIMESTAMP";
        if (baseType.Equals("BOOLEAN", StringComparison.Ordinal)) return "BOOLEAN";
        return "VARCHAR(255)";
    }

    private static string WithAnsiLength(string typeName, string length)
    {
        return string.IsNullOrWhiteSpace(length) ? typeName : $"{typeName}({length})";
    }

    private static string NormalizeDefault(string defaultValue)
    {
        return defaultValue.Trim();
    }

    private static ParsedSqliteType ParseDeclaredType(string? declaredType)
    {
        if (string.IsNullOrWhiteSpace(declaredType))
        {
            return new ParsedSqliteType("ANY", null, null, null, string.Empty, null);
        }

        var trimmedType = declaredType.Trim();
        var match = Regex.Match(trimmedType, @"^(?<name>[A-Za-z][A-Za-z0-9 ]*?)\s*\(\s*(?<first>\d+)\s*(?:,\s*(?<second>\d+)\s*)?\)$", RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return new ParsedSqliteType(trimmedType.ToUpperInvariant(), null, null, null, string.Empty, null);
        }

        var baseType = match.Groups["name"].Value.Trim().ToUpperInvariant();
        if (baseType.Contains("INT", StringComparison.Ordinal))
        {
            return new ParsedSqliteType(trimmedType.ToUpperInvariant(), null, null, null, string.Empty, null);
        }

        if (int.TryParse(match.Groups["first"].Value, out var first))
        {
            if (match.Groups["second"].Success && int.TryParse(match.Groups["second"].Value, out var second))
            {
                return new ParsedSqliteType(baseType, first, first, second, $"{first},{second}", first);
            }

            return new ParsedSqliteType(baseType, first, null, null, first.ToString(System.Globalization.CultureInfo.InvariantCulture), first);
        }

        return new ParsedSqliteType(trimmedType.ToUpperInvariant(), null, null, null, string.Empty, null);
    }

    private sealed record ParsedSqliteType(
        string DataType,
        int? MaxLength,
        int? Precision,
        int? Scale,
        string LengthDisplay,
        int? LengthSortValue);

    private static string NormalizeAction(string? action)
    {
        if (string.IsNullOrWhiteSpace(action) || action.Equals("NO ACTION", StringComparison.OrdinalIgnoreCase)) return "NO ACTION";
        return action.Trim().ToUpperInvariant();
    }

    private static string QuoteIdentifier(string identifier)
    {
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }

    private sealed class ForeignKeyDraft
    {
        public ForeignKeyDraft(string parentTable, string onDelete, string onUpdate)
        {
            ParentTable = parentTable;
            OnDelete = onDelete;
            OnUpdate = onUpdate;
        }

        public string ParentTable { get; }
        public string OnDelete { get; }
        public string OnUpdate { get; }
        public List<string> Columns { get; } = [];
        public List<string> ParentColumns { get; } = [];
    }
}
