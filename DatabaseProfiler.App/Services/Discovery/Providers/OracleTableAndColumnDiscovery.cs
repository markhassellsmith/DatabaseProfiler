using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Oracle.ManagedDataAccess.Client;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class OracleTableAndColumnDiscovery
{
    public static async Task<IReadOnlyList<SchemaTableModel>> LoadTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var tables = new List<SchemaTableModel>();

        await using var sqlConnection = new OracleConnection(OracleMetadataProvider.BuildConnectionString(connection, databaseName));
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                t.owner AS schema_name,
                t.table_name,
                NVL(t.num_rows, 0) AS row_count,
                NVL(c.column_count, 0) AS column_count,
                CASE WHEN pk.constraint_name IS NULL THEN 0 ELSE 1 END AS has_primary_key
            FROM all_tables t
            LEFT JOIN (
                SELECT owner, table_name, COUNT(*) AS column_count
                FROM all_tab_columns
                GROUP BY owner, table_name
            ) c ON c.owner = t.owner AND c.table_name = t.table_name
            LEFT JOIN (
                SELECT owner, table_name, constraint_name
                FROM all_constraints
                WHERE constraint_type = 'P'
            ) pk ON pk.owner = t.owner AND pk.table_name = t.table_name
            WHERE t.owner NOT IN ('SYS', 'SYSTEM', 'XDB', 'MDSYS', 'CTXSYS', 'ORDSYS', 'DBSNMP', 'APPQOSSYS', 'AUDSYS', 'GSMADMIN_INTERNAL', 'LBACSYS', 'OUTLN', 'WMSYS', 'ANONYMOUS')
            ORDER BY t.owner, t.table_name
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(new SchemaTableModel
            {
                SchemaName = reader.GetString(reader.GetOrdinal("schema_name")),
                Name = reader.GetString(reader.GetOrdinal("table_name")),
                RowCount = GetInt64(reader, "row_count"),
                ColumnCount = GetInt32(reader, "column_count"),
                HasPrimaryKey = GetInt32(reader, "has_primary_key") == 1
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

        await using var sqlConnection = new OracleConnection(OracleMetadataProvider.BuildConnectionString(connection, databaseName));
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.BindByName = true;
        command.CommandText = """
            SELECT
                c.column_id AS ordinal_position,
                c.column_name,
                c.data_type,
                c.data_length,
                c.data_precision,
                c.data_scale,
                c.char_used,
                c.char_col_decl_length,
                c.collation,
                c.nullable,
                c.identity_column,
                CASE WHEN pk.column_name IS NULL THEN 0 ELSE 1 END AS is_primary_key,
                CASE WHEN fk.column_name IS NULL THEN 0 ELSE 1 END AS is_foreign_key,
                CASE WHEN idx.column_name IS NULL THEN 0 ELSE 1 END AS is_indexed
            FROM all_tab_columns c
            LEFT JOIN (
                SELECT acc.owner, acc.table_name, acc.column_name
                FROM all_constraints ac
                INNER JOIN all_cons_columns acc
                    ON acc.owner = ac.owner
                   AND acc.table_name = ac.table_name
                   AND acc.constraint_name = ac.constraint_name
                WHERE ac.constraint_type = 'P'
            ) pk ON pk.owner = c.owner AND pk.table_name = c.table_name AND pk.column_name = c.column_name
            LEFT JOIN (
                SELECT acc.owner, acc.table_name, acc.column_name
                FROM all_constraints ac
                INNER JOIN all_cons_columns acc
                    ON acc.owner = ac.owner
                   AND acc.table_name = ac.table_name
                   AND acc.constraint_name = ac.constraint_name
                WHERE ac.constraint_type = 'R'
            ) fk ON fk.owner = c.owner AND fk.table_name = c.table_name AND fk.column_name = c.column_name
            LEFT JOIN (
                SELECT DISTINCT table_owner, table_name, column_name
                FROM all_ind_columns
            ) idx ON idx.table_owner = c.owner AND idx.table_name = c.table_name AND idx.column_name = c.column_name
            WHERE c.owner = :SchemaName
              AND c.table_name = :TableName
            ORDER BY c.column_id
            """;

        command.Parameters.Add("SchemaName", OracleDbType.Varchar2).Value = schemaName;
        command.Parameters.Add("TableName", OracleDbType.Varchar2).Value = tableName;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var dataType = GetString(reader, "data_type");
            var precision = GetNullableInt(reader, "data_precision");
            var scale = GetNullableInt(reader, "data_scale");
            var maxLength = ResolveMaxLength(reader, dataType);

            columns.Add(new SchemaColumnModel
            {
                Ordinal = GetInt32(reader, "ordinal_position"),
                Name = GetString(reader, "column_name"),
                DataType = dataType,
                SchemaName = schemaName,
                TableName = tableName,
                MaxLength = maxLength,
                PrecisionValue = precision,
                ScaleValue = scale,
                ColumnCollation = GetNullableString(reader, "collation"),
                LengthDisplay = BuildLengthDisplay(dataType, maxLength, precision, scale),
                LengthSortValue = maxLength ?? precision,
                IsNullable = string.Equals(GetString(reader, "nullable"), "Y", StringComparison.OrdinalIgnoreCase),
                IsIdentity = string.Equals(GetString(reader, "identity_column"), "YES", StringComparison.OrdinalIgnoreCase),
                IsComputed = false,
                IsPrimaryKey = GetInt32(reader, "is_primary_key") == 1,
                IsIndexed = GetInt32(reader, "is_indexed") == 1,
                IsForeignKey = GetInt32(reader, "is_foreign_key") == 1
            });
        }

        return columns;
    }

    private static int? ResolveMaxLength(OracleDataReader reader, string dataType)
    {
        if (dataType.Equals("VARCHAR2", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("NVARCHAR2", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("CHAR", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("NCHAR", StringComparison.OrdinalIgnoreCase))
        {
            var declaredLength = GetNullableInt(reader, "char_col_decl_length");
            if (declaredLength.HasValue)
            {
                return declaredLength;
            }
        }

        return GetNullableInt(reader, "data_length");
    }

    private static string BuildLengthDisplay(string dataType, int? maxLength, int? precision, int? scale)
    {
        if (precision.HasValue && scale.HasValue)
        {
            return $"{precision.Value},{scale.Value}";
        }

        if (precision.HasValue)
        {
            return precision.Value.ToString();
        }

        if (maxLength.HasValue)
        {
            return maxLength.Value.ToString();
        }

        return dataType.Equals("CLOB", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("NCLOB", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("BLOB", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("LONG", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("XMLTYPE", StringComparison.OrdinalIgnoreCase)
            ? "unbounded"
            : string.Empty;
    }

    private static int GetInt32(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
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

    private static long GetInt64(OracleDataReader reader, string columnName)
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
            _ => Convert.ToInt64(value)
        };
    }

    private static int? GetNullableInt(OracleDataReader reader, string columnName)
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

    private static string GetString(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.GetString(ordinal);
    }

    private static string? GetNullableString(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }
}
