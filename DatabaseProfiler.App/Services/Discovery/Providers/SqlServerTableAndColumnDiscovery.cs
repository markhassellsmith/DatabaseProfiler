using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class SqlServerTableAndColumnDiscovery
{
    public static async Task<List<SchemaColumnModel>> LoadColumnsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        var columns = new List<SchemaColumnModel>();
        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT
                -- Core Column Identity
                c.column_id AS ColumnId,
                c.name AS ColumnName,
                ty.name AS DataType,

                -- Data Type Attributes
                c.max_length AS MaxLength,
                c.precision AS PrecisionValue,
                c.scale AS ScaleValue,
                c.collation_name AS ColumnCollation,

                -- Common Column Properties
                c.is_nullable AS IsNullable,
                dc.definition AS DefaultDefinition,

                -- Special Column Types
                c.is_identity AS IsIdentity,
                CONVERT(bigint, ic.seed_value) AS IdentitySeed,
                CONVERT(bigint, ic.increment_value) AS IdentityIncrement,
                c.is_computed AS IsComputed,
                cc.definition AS ComputedDefinition,

                -- Keys and Indexes
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM sys.key_constraints kc
                    INNER JOIN sys.index_columns ixc ON ixc.object_id = kc.parent_object_id AND ixc.index_id = kc.unique_index_id
                    WHERE kc.[type] = 'PK'
                      AND kc.parent_object_id = c.object_id
                      AND ixc.column_id = c.column_id
                ) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS IsPrimaryKey,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM sys.index_columns ixc
                    INNER JOIN sys.indexes i ON i.object_id = ixc.object_id AND i.index_id = ixc.index_id
                    WHERE i.object_id = c.object_id
                      AND ixc.column_id = c.column_id
                      AND i.is_hypothetical = 0
                      AND i.name IS NOT NULL
                ) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS IsIndexed,
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM sys.foreign_key_columns fkc
                    WHERE fkc.parent_object_id = c.object_id
                      AND fkc.parent_column_id = c.column_id
                ) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS IsForeignKey
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            INNER JOIN sys.columns c ON c.object_id = t.object_id
            INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
            LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
            WHERE s.name = @SchemaName
              AND t.name = @TableName
            ORDER BY c.column_id;
            """;
        command.Parameters.Add(new SqlParameter("@SchemaName", System.Data.SqlDbType.NVarChar, 128) { Value = schemaName });
        command.Parameters.Add(new SqlParameter("@TableName", System.Data.SqlDbType.NVarChar, 128) { Value = tableName });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var columnIdOrdinal = reader.GetOrdinal("ColumnId");
        var columnNameOrdinal = reader.GetOrdinal("ColumnName");
        var dataTypeOrdinal = reader.GetOrdinal("DataType");
        var maxLengthOrdinal = reader.GetOrdinal("MaxLength");
        var precisionValueOrdinal = reader.GetOrdinal("PrecisionValue");
        var scaleValueOrdinal = reader.GetOrdinal("ScaleValue");
        var columnCollationOrdinal = reader.GetOrdinal("ColumnCollation");
        var isNullableOrdinal = reader.GetOrdinal("IsNullable");
        var defaultDefinitionOrdinal = reader.GetOrdinal("DefaultDefinition");
        var isIdentityOrdinal = reader.GetOrdinal("IsIdentity");
        var identitySeedOrdinal = reader.GetOrdinal("IdentitySeed");
        var identityIncrementOrdinal = reader.GetOrdinal("IdentityIncrement");
        var isComputedOrdinal = reader.GetOrdinal("IsComputed");
        var computedDefinitionOrdinal = reader.GetOrdinal("ComputedDefinition");
        var isPrimaryKeyOrdinal = reader.GetOrdinal("IsPrimaryKey");
        var isIndexedOrdinal = reader.GetOrdinal("IsIndexed");
        var isForeignKeyOrdinal = reader.GetOrdinal("IsForeignKey");

        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(new SchemaColumnModel
            {
                Ordinal = reader.GetInt32(columnIdOrdinal),
                Name = reader.GetString(columnNameOrdinal),
                DataType = reader.GetString(dataTypeOrdinal),
                SchemaName = schemaName,
                TableName = tableName,
                MaxLength = await reader.IsDBNullAsync(maxLengthOrdinal, cancellationToken) ? null : reader.GetInt16(maxLengthOrdinal),
                PrecisionValue = reader.GetByte(precisionValueOrdinal),
                ScaleValue = reader.GetByte(scaleValueOrdinal),
                ColumnCollation = await reader.IsDBNullAsync(columnCollationOrdinal, cancellationToken) ? null : reader.GetString(columnCollationOrdinal),
                LengthDisplay = GetLengthDisplay(reader, maxLengthOrdinal, dataTypeOrdinal),
                LengthSortValue = GetLengthSortValue(reader, maxLengthOrdinal, dataTypeOrdinal),
                IsNullable = reader.GetBoolean(isNullableOrdinal),
                DefaultValue = await reader.IsDBNullAsync(defaultDefinitionOrdinal, cancellationToken) ? null : reader.GetString(defaultDefinitionOrdinal),
                IsIdentity = reader.GetBoolean(isIdentityOrdinal),
                IdentitySeed = await reader.IsDBNullAsync(identitySeedOrdinal, cancellationToken) ? null : reader.GetInt64(identitySeedOrdinal),
                IdentityIncrement = await reader.IsDBNullAsync(identityIncrementOrdinal, cancellationToken) ? null : reader.GetInt64(identityIncrementOrdinal),
                IsComputed = reader.GetBoolean(isComputedOrdinal),
                ComputedDefinition = await reader.IsDBNullAsync(computedDefinitionOrdinal, cancellationToken) ? null : reader.GetString(computedDefinitionOrdinal),
                IsPrimaryKey = reader.GetBoolean(isPrimaryKeyOrdinal),
                IsIndexed = reader.GetBoolean(isIndexedOrdinal),
                IsForeignKey = reader.GetBoolean(isForeignKeyOrdinal),
                Metadata = GetMetadata(reader, columnIdOrdinal, isPrimaryKeyOrdinal, isIndexedOrdinal)
            });
        }

        return columns.OrderBy(column => column.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<List<SchemaTableModel>> LoadTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? selectedSchemas = null)
    {
        var tables = new List<SchemaTableModel>();
        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        var schemaScopeFilter = AddSchemaScopeParameters(command, selectedSchemas, "TableSchemaScope");
        command.CommandText = $"""
            SELECT
                s.name AS SchemaName,
                t.name AS TableName,
                ISNULL((SELECT SUM(CAST(ps.row_count AS bigint))
                        FROM sys.dm_db_partition_stats ps
                        WHERE ps.object_id = t.object_id
                          AND ps.index_id IN (0, 1)), 0) AS [RowCount],
                ISNULL((SELECT COUNT(*)
                        FROM sys.columns c
                        WHERE c.object_id = t.object_id), 0) AS [ColumnCount],
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM sys.key_constraints kc
                    WHERE kc.parent_object_id = t.object_id
                      AND kc.[type] = 'PK'
                ) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS HasPrimaryKey
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE 1 = 1{schemaScopeFilter}
            ORDER BY s.name, t.name;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(new SchemaTableModel
            {
                ColumnCount = reader.GetInt32(reader.GetOrdinal("ColumnCount")),
                HasPrimaryKey = reader.GetBoolean(reader.GetOrdinal("HasPrimaryKey")),
                Name = reader.GetString(reader.GetOrdinal("TableName")),
                RowCount = reader.GetInt64(reader.GetOrdinal("RowCount")),
                SchemaName = reader.GetString(reader.GetOrdinal("SchemaName"))
            });
        }

        return tables.OrderBy(table => table.SchemaName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(table => table.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<IReadOnlyList<string>> LoadSchemaScopesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        var schemas = new List<string>();
        var connectionString = connection.BuildConnectionString(databaseName);

        await using var sqlConnection = new SqlConnection(connectionString);
        await sqlConnection.OpenAsync(cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT s.name AS SchemaName
            FROM sys.schemas s
            WHERE EXISTS (
                    SELECT 1
                    FROM sys.tables t
                    WHERE t.schema_id = s.schema_id
                )
               OR EXISTS (
                    SELECT 1
                    FROM sys.views v
                    WHERE v.schema_id = s.schema_id
                )
               OR EXISTS (
                    SELECT 1
                    FROM sys.objects o
                    WHERE o.schema_id = s.schema_id
                      AND o.type IN ('P', 'FN', 'IF', 'TF')
                )
               OR EXISTS (
                    SELECT 1
                    FROM sys.types ty
                    WHERE ty.schema_id = s.schema_id
                      AND ty.is_user_defined = 1
                )
            ORDER BY s.name;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            schemas.Add(reader.GetString(reader.GetOrdinal("SchemaName")));
        }

        return schemas;
    }

    private static string GetMetadata(SqlDataReader reader, int columnIdOrdinal, int isPrimaryKeyOrdinal, int isIndexedOrdinal)
    {
        var metadata = new List<string>();

        var columnId = reader.GetInt32(columnIdOrdinal);
        metadata.Add($"Ordinal {columnId}");

        if (reader.GetBoolean(isPrimaryKeyOrdinal))
        {
            metadata.Add("Primary key");
        }

        if (reader.GetBoolean(isIndexedOrdinal))
        {
            metadata.Add("Indexed");
        }

        if (reader.GetBoolean(reader.GetOrdinal("IsForeignKey")))
        {
            metadata.Add("Foreign key");
        }

        return string.Join(", ", metadata);
    }

    private static string GetLengthDisplay(SqlDataReader reader, int maxLengthOrdinal, int dataTypeOrdinal)
    {
        var dataType = reader.GetString(dataTypeOrdinal).Trim();
        var maxLength = reader.GetInt16(maxLengthOrdinal);

        if (maxLength < 0)
        {
            return "MAX";
        }

        if (IsUnicodeCharacterType(dataType))
        {
            return (maxLength / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (IsCharacterType(dataType) || IsBinaryType(dataType))
        {
            return maxLength.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return string.Empty;
    }

    private static int? GetLengthSortValue(SqlDataReader reader, int maxLengthOrdinal, int dataTypeOrdinal)
    {
        var dataType = reader.GetString(dataTypeOrdinal).Trim();
        var maxLength = reader.GetInt16(maxLengthOrdinal);

        if (maxLength < 0)
        {
            return int.MaxValue;
        }

        if (IsUnicodeCharacterType(dataType))
        {
            return maxLength / 2;
        }

        if (IsCharacterType(dataType) || IsBinaryType(dataType))
        {
            return maxLength;
        }

        return null;
    }

    private static bool IsCharacterType(string dataType)
    {
        return dataType.Equals("char", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("varchar", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("nchar", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("nvarchar", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("binary", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("varbinary", StringComparison.OrdinalIgnoreCase);
    }

    private static string AddSchemaScopeParameters(SqlCommand command, IReadOnlyCollection<string>? selectedSchemas, string parameterPrefix)
    {
        if (selectedSchemas is null || selectedSchemas.Count == 0)
        {
            return string.Empty;
        }

        var normalizedSchemas = selectedSchemas
            .Where(schema => !string.IsNullOrWhiteSpace(schema))
            .Select(schema => schema.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (normalizedSchemas.Length == 0)
        {
            return string.Empty;
        }

        var parameters = new List<string>(normalizedSchemas.Length);
        for (var index = 0; index < normalizedSchemas.Length; index++)
        {
            var parameterName = $"@{parameterPrefix}{index}";
            parameters.Add(parameterName);
            command.Parameters.Add(new SqlParameter(parameterName, System.Data.SqlDbType.NVarChar, 128) { Value = normalizedSchemas[index] });
        }

        return $" AND s.name IN ({string.Join(", ", parameters)})";
    }

    private static bool IsUnicodeCharacterType(string dataType)
    {
        return dataType.Equals("nchar", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("nvarchar", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBinaryType(string dataType)
    {
        return dataType.Equals("binary", StringComparison.OrdinalIgnoreCase)
            || dataType.Equals("varbinary", StringComparison.OrdinalIgnoreCase);
    }
}
