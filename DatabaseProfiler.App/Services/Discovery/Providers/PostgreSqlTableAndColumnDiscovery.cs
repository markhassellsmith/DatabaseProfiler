using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Npgsql;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class PostgreSqlTableAndColumnDiscovery
{
    public static async Task<IReadOnlyList<SchemaTableModel>> LoadTablesAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var tables = new List<SchemaTableModel>();
        var connectionString = PostgreSqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new NpgsqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                ns.nspname AS schema_name,
                cls.relname AS table_name,
                GREATEST(COALESCE(stat.n_live_tup, cls.reltuples::bigint, 0), 0) AS row_count,
                COALESCE(cols.column_count, 0) AS column_count,
                EXISTS (
                    SELECT 1
                    FROM pg_constraint con
                    WHERE con.conrelid = cls.oid
                      AND con.contype = 'p'
                ) AS has_primary_key
            FROM pg_class cls
            INNER JOIN pg_namespace ns ON ns.oid = cls.relnamespace
            LEFT JOIN pg_stat_user_tables stat ON stat.relid = cls.oid
            LEFT JOIN (
                SELECT table_schema, table_name, COUNT(*)::int AS column_count
                FROM information_schema.columns
                GROUP BY table_schema, table_name
            ) cols ON cols.table_schema = ns.nspname AND cols.table_name = cls.relname
            WHERE cls.relkind IN ('r', 'p')
              AND ns.nspname NOT IN ('information_schema', 'pg_catalog')
              AND ns.nspname NOT LIKE 'pg_toast%'
            ORDER BY ns.nspname, cls.relname;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var schemaNameOrdinal = reader.GetOrdinal("schema_name");
        var tableNameOrdinal = reader.GetOrdinal("table_name");
        var rowCountOrdinal = reader.GetOrdinal("row_count");
        var columnCountOrdinal = reader.GetOrdinal("column_count");
        var hasPrimaryKeyOrdinal = reader.GetOrdinal("has_primary_key");

        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(new SchemaTableModel
            {
                SchemaName = reader.GetString(schemaNameOrdinal),
                Name = reader.GetString(tableNameOrdinal),
                RowCount = reader.IsDBNull(rowCountOrdinal) ? 0L : reader.GetInt64(rowCountOrdinal),
                ColumnCount = reader.IsDBNull(columnCountOrdinal) ? 0 : reader.GetInt32(columnCountOrdinal),
                HasPrimaryKey = !reader.IsDBNull(hasPrimaryKeyOrdinal) && reader.GetBoolean(hasPrimaryKeyOrdinal)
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
        var connectionString = PostgreSqlMetadataProvider.BuildConnectionString(connection, databaseName);

        await using var sqlConnection = new NpgsqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                c.ordinal_position,
                c.column_name,
                c.data_type,
                c.udt_schema,
                c.udt_name,
                c.character_maximum_length,
                c.numeric_precision,
                c.numeric_scale,
                c.collation_name,
                c.is_nullable,
                c.column_default,
                (c.is_identity = 'YES') AS is_identity,
                NULLIF(c.identity_start, '')::bigint AS identity_seed,
                NULLIF(c.identity_increment, '')::bigint AS identity_increment,
                (c.is_generated = 'ALWAYS') AS is_computed,
                c.generation_expression,
                EXISTS (
                    SELECT 1
                    FROM pg_constraint con
                    INNER JOIN pg_attribute att ON att.attrelid = con.conrelid AND att.attname = c.column_name
                    WHERE con.conrelid = cls.oid
                      AND con.contype = 'p'
                      AND att.attnum = ANY(con.conkey)
                ) AS is_primary_key,
                EXISTS (
                    SELECT 1
                    FROM pg_index idx
                    INNER JOIN pg_attribute att ON att.attrelid = idx.indrelid AND att.attname = c.column_name
                    WHERE idx.indrelid = cls.oid
                      AND att.attnum = ANY(idx.indkey)
                ) AS is_indexed,
                EXISTS (
                    SELECT 1
                    FROM pg_constraint con
                    INNER JOIN pg_attribute att ON att.attrelid = con.conrelid AND att.attname = c.column_name
                    WHERE con.conrelid = cls.oid
                      AND con.contype = 'f'
                      AND att.attnum = ANY(con.conkey)
                ) AS is_foreign_key
            FROM information_schema.columns c
            INNER JOIN pg_namespace ns ON ns.nspname = c.table_schema
            INNER JOIN pg_class cls ON cls.relnamespace = ns.oid AND cls.relname = c.table_name AND cls.relkind IN ('r', 'p')
            WHERE c.table_schema = @SchemaName
              AND c.table_name = @TableName
            ORDER BY c.ordinal_position;
            """;

        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@TableName", tableName);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var dataType = GetString(reader, "data_type");
            var maxLength = GetNullableInt(reader, "character_maximum_length");
            var precision = GetNullableInt(reader, "numeric_precision");
            var scale = GetNullableInt(reader, "numeric_scale");

            columns.Add(new SchemaColumnModel
            {
                Ordinal = GetInt32(reader, "ordinal_position"),
                Name = GetString(reader, "column_name"),
                DataType = dataType,
                SchemaName = schemaName,
                TableName = tableName,
                UdtSchemaName = GetNullableString(reader, "udt_schema"),
                UdtName = GetNullableString(reader, "udt_name"),
                MaxLength = maxLength,
                PrecisionValue = precision,
                ScaleValue = scale,
                ColumnCollation = GetNullableString(reader, "collation_name"),
                LengthDisplay = BuildLengthDisplay(dataType, maxLength, precision, scale),
                LengthSortValue = maxLength ?? precision,
                IsNullable = string.Equals(GetString(reader, "is_nullable"), "YES", StringComparison.OrdinalIgnoreCase),
                DefaultValue = GetNullableString(reader, "column_default"),
                IsIdentity = GetBoolean(reader, "is_identity"),
                IdentitySeed = GetNullableInt64(reader, "identity_seed"),
                IdentityIncrement = GetNullableInt64(reader, "identity_increment"),
                IsComputed = GetBoolean(reader, "is_computed"),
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
            || dataType.Equals("json", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("jsonb", StringComparison.OrdinalIgnoreCase)
            ? "unbounded"
            : string.Empty;
    }

    private static int GetInt32(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.GetInt32(ordinal);
    }

    private static int? GetNullableInt(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            int intValue => intValue,
            short shortValue => shortValue,
            long longValue => longValue > int.MaxValue || longValue < int.MinValue ? null : (int?)longValue,
            byte byteValue => byteValue,
            _ => Convert.ToInt32(value)
        };
    }

    private static long? GetNullableInt64(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            long longValue => longValue,
            int intValue => intValue,
            short shortValue => shortValue,
            _ => Convert.ToInt64(value)
        };
    }

    private static string GetString(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.GetString(ordinal);
    }

    private static string? GetNullableString(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static bool GetBoolean(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return false;
        }

        return reader.GetBoolean(ordinal);
    }
}
