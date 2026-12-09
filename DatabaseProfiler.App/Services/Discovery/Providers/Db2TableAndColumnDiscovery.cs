using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using IBM.Data.Db2;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class Db2TableAndColumnDiscovery
{
    public static async Task<IReadOnlyList<SchemaTableModel>> LoadTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var tables = new List<SchemaTableModel>();
        await using var sqlConnection = new DB2Connection(Db2MetadataProvider.BuildConnectionString(connection, databaseName));
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.tabschema AS schema_name,
                t.tabname AS table_name,
                COALESCE(t.card, 0) AS row_count,
                (
                    SELECT COUNT(*)
                    FROM syscat.columns c
                    WHERE c.tabschema = t.tabschema
                      AND c.tabname = t.tabname
                ) AS column_count,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM syscat.tabconst tc
                    WHERE tc.tabschema = t.tabschema
                      AND tc.tabname = t.tabname
                      AND tc.type = 'P'
                ) THEN 1 ELSE 0 END AS has_primary_key
            FROM syscat.tables t
            WHERE t.type = 'T'
              AND t.tabschema NOT LIKE 'SYS%'
              AND t.tabschema <> 'NULLID'
            ORDER BY t.tabschema, t.tabname;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var catalogRowCount = ReadInt64(reader, "row_count");
            tables.Add(new SchemaTableModel
            {
                SchemaName = ReadString(reader, "schema_name"),
                Name = ReadString(reader, "table_name"),
                RowCount = catalogRowCount >= 0 ? catalogRowCount : 0L,
                RowCountIsExact = false,
                ColumnCount = ReadInt32(reader, "column_count"),
                HasPrimaryKey = ReadBoolean(reader, "has_primary_key")
            });
        }

        await reader.CloseAsync();

        foreach (var table in tables)
        {
            var cacheKey = ConnectionSessionState.GetTableRowCountCacheKey(
                connection.ServerName ?? string.Empty,
                databaseName,
                table.SchemaName,
                table.Name);

            if (connection.TableRowCountCache.TryGetValue(cacheKey, out var cachedCount))
            {
                table.RowCount = cachedCount;
                table.RowCountIsExact = true;
                continue;
            }

            try
            {
                await using var countCommand = sqlConnection.CreateCommand();
                countCommand.CommandText = $"SELECT COUNT(*) FROM {QuoteIdentifier(table.SchemaName)}.{QuoteIdentifier(table.Name)}";
                var countValue = await countCommand.ExecuteScalarAsync(cancellationToken);

                table.RowCount = Convert.ToInt64(countValue);
                table.RowCountIsExact = true;
                connection.TableRowCountCache[cacheKey] = table.RowCount;
            }
            catch (DB2Exception)
            {
                table.RowCount = table.RowCount < 0 ? 0L : table.RowCount;
                table.RowCountIsExact = false;
            }
        }

        return tables;
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"")}\"";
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
        await using var sqlConnection = new DB2Connection(Db2MetadataProvider.BuildConnectionString(connection, databaseName));
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                c.colno + 1 AS ordinal_position,
                c.colname AS column_name,
                c.typename AS data_type_name,
                c.length AS max_length,
                c.scale AS numeric_scale,
                c.nulls AS is_nullable,
                c.default AS column_default,
                c.identity AS is_identity,
                c.generated AS generated_mode,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM syscat.keycoluse k
                    INNER JOIN syscat.tabconst tc
                      ON tc.constname = k.constname
                     AND tc.tabschema = k.tabschema
                     AND tc.tabname = k.tabname
                    WHERE tc.type = 'P'
                      AND k.tabschema = c.tabschema
                      AND k.tabname = c.tabname
                      AND k.colname = c.colname
                ) THEN 1 ELSE 0 END AS is_primary_key,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM syscat.indexes idx
                    INNER JOIN syscat.indexcoluse i
                      ON i.indschema = idx.indschema
                     AND i.indname = idx.indname
                    WHERE idx.tabschema = c.tabschema
                      AND idx.tabname = c.tabname
                      AND i.colname = c.colname
                ) THEN 1 ELSE 0 END AS is_indexed,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM syscat.keycoluse k
                    INNER JOIN syscat.tabconst tc
                      ON tc.constname = k.constname
                     AND tc.tabschema = k.tabschema
                     AND tc.tabname = k.tabname
                    WHERE tc.type = 'F'
                      AND k.tabschema = c.tabschema
                      AND k.tabname = c.tabname
                      AND k.colname = c.colname
                ) THEN 1 ELSE 0 END AS is_foreign_key
            FROM syscat.columns c
            WHERE c.tabschema = ?
              AND c.tabname = ?
            ORDER BY c.colno;
            """;
        command.Parameters.Add(new DB2Parameter { Value = schemaName.ToUpperInvariant() });
        command.Parameters.Add(new DB2Parameter { Value = tableName.ToUpperInvariant() });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var typeName = ReadString(reader, "data_type_name");
            var maxLength = ReadNullableInt(reader, "max_length");
            var scale = ReadNullableInt(reader, "numeric_scale");

            columns.Add(new SchemaColumnModel
            {
                Ordinal = ReadInt32(reader, "ordinal_position"),
                Name = ReadString(reader, "column_name"),
                DataType = BuildDataTypeDisplay(typeName, maxLength, scale),
                SchemaName = schemaName,
                TableName = tableName,
                MaxLength = maxLength,
                ScaleValue = scale,
                LengthDisplay = BuildLengthDisplay(typeName, maxLength, scale),
                LengthSortValue = maxLength,
                IsNullable = string.Equals(ReadString(reader, "is_nullable"), "Y", StringComparison.OrdinalIgnoreCase),
                DefaultValue = ReadNullableString(reader, "column_default"),
                IsIdentity = string.Equals(ReadString(reader, "is_identity"), "Y", StringComparison.OrdinalIgnoreCase),
                IsComputed = IsGeneratedColumn(ReadNullableString(reader, "generated_mode")),
                ComputedDefinition = null,
                IsPrimaryKey = ReadBoolean(reader, "is_primary_key"),
                IsIndexed = ReadBoolean(reader, "is_indexed"),
                IsForeignKey = ReadBoolean(reader, "is_foreign_key")
            });
        }

        return columns;
    }

    private static bool IsGeneratedColumn(string? generatedMode)
    {
        return !string.IsNullOrWhiteSpace(generatedMode)
            && !string.Equals(generatedMode, "N", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildDataTypeDisplay(string typeName, int? maxLength, int? scale)
    {
        if (typeName.Equals("DECIMAL", StringComparison.OrdinalIgnoreCase)
            || typeName.Equals("NUMERIC", StringComparison.OrdinalIgnoreCase))
        {
            if (maxLength.HasValue && scale.HasValue)
            {
                return $"{typeName}({maxLength.Value},{scale.Value})";
            }

            if (maxLength.HasValue)
            {
                return $"{typeName}({maxLength.Value})";
            }
        }

        if (typeName is "VARCHAR" or "CHARACTER" or "CHAR" or "VARGRAPHIC" or "GRAPHIC")
        {
            return maxLength.HasValue
                ? $"{typeName}({maxLength.Value})"
                : typeName;
        }

        return typeName;
    }

    private static string BuildLengthDisplay(string typeName, int? maxLength, int? scale)
    {
        if (maxLength.HasValue)
        {
            if (typeName.Equals("DECIMAL", StringComparison.OrdinalIgnoreCase)
                || typeName.Equals("NUMERIC", StringComparison.OrdinalIgnoreCase))
            {
                return scale.HasValue
                    ? $"{maxLength.Value},{scale.Value}"
                    : maxLength.Value.ToString();
            }

            return maxLength.Value.ToString();
        }

        return string.Empty;
    }

    private static string ReadString(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return string.Empty;
        }

        return (Convert.ToString(reader.GetValue(ordinal)) ?? string.Empty).TrimEnd();
    }

    private static string? ReadNullableString(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal)
            ? null
            : Convert.ToString(reader.GetValue(ordinal));
    }

    private static int ReadInt32(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return 0;
        }

        return Convert.ToInt32(reader.GetValue(ordinal));
    }

    private static int? ReadNullableInt(System.Data.Common.DbDataReader reader, string columnName)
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
            long longValue => longValue > int.MaxValue || longValue < int.MinValue ? null : (int?)longValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            decimal decimalValue => decimalValue > int.MaxValue || decimalValue < int.MinValue ? null : (int?)decimalValue,
            _ => null
        };
    }

    private static long ReadInt64(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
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
            decimal decimalValue => decimalValue > long.MaxValue || decimalValue < long.MinValue ? 0L : (long)decimalValue,
            _ => 0L
        };
    }

    private static bool ReadBoolean(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return false;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            bool boolValue => boolValue,
            int intValue => intValue != 0,
            long longValue => longValue != 0,
            short shortValue => shortValue != 0,
            byte byteValue => byteValue != 0,
            _ => Convert.ToBoolean(value)
        };
    }
}
