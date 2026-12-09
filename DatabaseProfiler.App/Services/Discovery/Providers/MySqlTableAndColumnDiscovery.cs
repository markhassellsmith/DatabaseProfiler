using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using MySqlConnector;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MySqlTableAndColumnDiscovery
{
    public static async Task<IReadOnlyList<SchemaTableModel>> LoadTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var tables = new List<SchemaTableModel>();
        var connectionString = MySqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new MySqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.table_schema AS schema_name,
                t.table_name,
                COALESCE(t.table_rows, 0) AS row_count,
                COALESCE(cols.column_count, 0) AS column_count,
                EXISTS (
                    SELECT 1
                    FROM information_schema.table_constraints tc
                    WHERE tc.table_schema = t.table_schema
                      AND tc.table_name = t.table_name
                      AND tc.constraint_type = 'PRIMARY KEY'
                ) AS has_primary_key
            FROM information_schema.tables t
            LEFT JOIN (
                SELECT table_schema, table_name, COUNT(*) AS column_count
                FROM information_schema.columns
                GROUP BY table_schema, table_name
            ) cols ON cols.table_schema = t.table_schema AND cols.table_name = t.table_name
            WHERE t.table_schema = DATABASE()
              AND t.table_type = 'BASE TABLE'
            ORDER BY t.table_schema, t.table_name;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var schemaOrdinal = reader.GetOrdinal("schema_name");
        var tableOrdinal = reader.GetOrdinal("table_name");
        var rowCountOrdinal = reader.GetOrdinal("row_count");
        var columnCountOrdinal = reader.GetOrdinal("column_count");
        var hasPrimaryKeyOrdinal = reader.GetOrdinal("has_primary_key");

        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(new SchemaTableModel
            {
                SchemaName = reader.GetString(schemaOrdinal),
                Name = reader.GetString(tableOrdinal),
                RowCount = ReadInt64(reader, rowCountOrdinal),
                ColumnCount = ReadInt32(reader, columnCountOrdinal),
                HasPrimaryKey = ReadBoolean(reader, hasPrimaryKeyOrdinal)
            });
        }

        return tables;
    }

    public static async Task<IReadOnlyList<SchemaColumnModel>> LoadColumnsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var columns = new List<SchemaColumnModel>();
        var connectionString = MySqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new MySqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                c.ordinal_position,
                c.column_name,
                c.data_type,
                c.column_type,
                c.character_maximum_length,
                c.numeric_precision,
                c.numeric_scale,
                c.collation_name,
                c.is_nullable,
                c.column_default,
                c.extra,
                c.generation_expression,
                EXISTS (
                    SELECT 1
                    FROM information_schema.table_constraints tc
                    INNER JOIN information_schema.key_column_usage kcu
                        ON kcu.constraint_schema = tc.constraint_schema
                       AND kcu.constraint_name = tc.constraint_name
                       AND kcu.table_schema = tc.table_schema
                       AND kcu.table_name = tc.table_name
                    WHERE tc.constraint_type = 'PRIMARY KEY'
                      AND tc.table_schema = c.table_schema
                      AND tc.table_name = c.table_name
                      AND kcu.column_name = c.column_name
                ) AS is_primary_key,
                EXISTS (
                    SELECT 1
                    FROM information_schema.statistics s
                    WHERE s.table_schema = c.table_schema
                      AND s.table_name = c.table_name
                      AND s.column_name = c.column_name
                ) AS is_indexed,
                EXISTS (
                    SELECT 1
                    FROM information_schema.key_column_usage kcu
                    WHERE kcu.table_schema = c.table_schema
                      AND kcu.table_name = c.table_name
                      AND kcu.column_name = c.column_name
                      AND kcu.referenced_table_name IS NOT NULL
                ) AS is_foreign_key
            FROM information_schema.columns c
            WHERE c.table_schema = DATABASE()
              AND c.table_name = @TableName
            ORDER BY c.ordinal_position;
            """;
        command.Parameters.AddWithValue("@TableName", tableName);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var dataType = GetString(reader, "data_type");
            var columnType = GetString(reader, "column_type");
            var maxLength = GetNullableInt(reader, "character_maximum_length");
            var precision = GetNullableInt(reader, "numeric_precision");
            var scale = GetNullableInt(reader, "numeric_scale");
            var extra = GetNullableString(reader, "extra");

            columns.Add(new SchemaColumnModel
            {
                Ordinal = GetInt32(reader, "ordinal_position"),
                Name = GetString(reader, "column_name"),
                DataType = columnType,
                SchemaName = schemaName,
                TableName = tableName,
                MaxLength = maxLength,
                PrecisionValue = precision,
                ScaleValue = scale,
                ColumnCollation = GetNullableString(reader, "collation_name"),
                LengthDisplay = BuildLengthDisplay(dataType, maxLength, precision, scale),
                LengthSortValue = maxLength ?? precision,
                IsNullable = string.Equals(GetString(reader, "is_nullable"), "YES", StringComparison.OrdinalIgnoreCase),
                DefaultValue = GetNullableString(reader, "column_default"),
                IsIdentity = ContainsIgnoreCase(extra, "auto_increment"),
                IdentitySeed = null,
                IdentityIncrement = null,
                IsComputed = !string.IsNullOrWhiteSpace(GetNullableString(reader, "generation_expression")),
                ComputedDefinition = GetNullableString(reader, "generation_expression"),
                IsPrimaryKey = GetBoolean(reader, "is_primary_key"),
                IsIndexed = GetBoolean(reader, "is_indexed"),
                IsForeignKey = GetBoolean(reader, "is_foreign_key")
            });
        }

        return columns;
    }

    private static string BuildLengthDisplay(string dataType, int? maxLength, int? precision, int? scale)
    {
        if (maxLength.HasValue)
        {
            return maxLength.Value.ToString();
        }

        if (precision.HasValue && scale.HasValue)
        {
            return $"{precision.Value},{scale.Value}";
        }

        if (precision.HasValue)
        {
            return precision.Value.ToString();
        }

        return dataType.Equals("text", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("mediumtext", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("longtext", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("json", StringComparison.OrdinalIgnoreCase)
            ? "unbounded"
            : string.Empty;
    }

    private static bool ContainsIgnoreCase(string? value, string candidate)
    {
        return !string.IsNullOrWhiteSpace(value)
            && value.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static int GetInt32(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return ReadInt32(reader, ordinal);
    }

    private static int ReadInt32(MySqlDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return 0;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            int intValue => intValue,
            long longValue => longValue > int.MaxValue || longValue < int.MinValue ? 0 : (int)longValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            decimal decimalValue => decimalValue > int.MaxValue || decimalValue < int.MinValue ? 0 : (int)decimalValue,
            _ => Convert.ToInt32(value)
        };
    }

    private static long ReadInt64(MySqlDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return 0L;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            long longValue => longValue,
            int intValue => intValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            decimal decimalValue => (long)decimalValue,
            _ => Convert.ToInt64(value)
        };
    }

    private static int? GetNullableInt(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : ReadInt32(reader, ordinal);
    }

    private static string GetString(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.GetString(ordinal);
    }

    private static string? GetNullableString(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static bool GetBoolean(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return ReadBoolean(reader, ordinal);
    }

    private static bool ReadBoolean(MySqlDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return false;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            bool boolValue => boolValue,
            sbyte signedByte => signedByte != 0,
            byte unsignedByte => unsignedByte != 0,
            short shortValue => shortValue != 0,
            int intValue => intValue != 0,
            long longValue => longValue != 0,
            _ => Convert.ToBoolean(value)
        };
    }
}
