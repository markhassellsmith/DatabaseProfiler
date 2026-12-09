using System.Data;
using System.Data.OleDb;
using System.Globalization;
using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

internal static class MicrosoftAccessTableAndColumnDiscovery
{
    public static async Task<IReadOnlyList<SchemaTableModel>> LoadTablesAsync(
        OleDbConnection connection,
        CancellationToken cancellationToken)
    {
        var tableNames = LoadTableNames(connection);
        var tables = new List<SchemaTableModel>(tableNames.Count);

        var tableMetadata = TryLoadDaoTableMetadata(connection.DataSource);

        foreach (var tableName in tableNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var columns = LoadColumnRows(connection, tableName);
            var primaryKeys = LoadPrimaryKeyColumns(connection, tableName);
            var rowCount = await CountRowsAsync(connection, tableName, cancellationToken);
            tableMetadata.TryGetValue(tableName, out var daoMetadata);

            tables.Add(new SchemaTableModel
            {
                SchemaName = string.Empty,
                Name = tableName,
                ColumnCount = columns.Rows.Count,
                HasPrimaryKey = primaryKeys.Count > 0,
                IsLinkedTable = daoMetadata?.IsLinked == true,
                LinkedSourceName = daoMetadata?.SourceTableName,
                LinkedConnectionString = daoMetadata?.ConnectionString,
                RowCount = rowCount,
                RowCountIsExact = true
            });
        }

        return tables
            .OrderBy(table => table.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<SchemaColumnModel> LoadColumns(
        OleDbConnection connection,
        string tableName)
    {
        var columnRows = LoadColumnRows(connection, tableName);
        var primaryKeys = LoadPrimaryKeyColumns(connection, tableName);
        var indexedColumns = LoadIndexedColumns(connection, tableName);
        var foreignKeys = LoadForeignKeyColumns(connection, tableName);
        var columns = new List<SchemaColumnModel>(columnRows.Rows.Count);

        foreach (DataRow row in columnRows.Rows)
        {
            var name = GetString(row, "COLUMN_NAME");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var ordinal = GetInt32(row, "ORDINAL_POSITION");
            var dataType = GetOleDbDataType(row);
            var maxLength = GetNullableInt32(row, "CHARACTER_MAXIMUM_LENGTH");
            var precision = GetNullableInt32(row, "NUMERIC_PRECISION");
            var scale = GetNullableInt32(row, "NUMERIC_SCALE");
            var isPrimaryKey = primaryKeys.Contains(name);
            var isIndexed = indexedColumns.Contains(name);
            var isForeignKey = foreignKeys.Contains(name);

            columns.Add(new SchemaColumnModel
            {
                Ordinal = ordinal,
                Name = name,
                DataType = dataType,
                SchemaName = string.Empty,
                TableName = tableName,
                MaxLength = maxLength,
                PrecisionValue = precision,
                ScaleValue = scale,
                LengthDisplay = GetLengthDisplay(maxLength, precision, scale, dataType),
                LengthSortValue = IsCharacterType(dataType) ? maxLength : null,
                IsNullable = GetBoolean(row, "IS_NULLABLE"),
                DefaultValue = GetNullableString(row, "COLUMN_DEFAULT"),
                IsIdentity = false,
                IsComputed = false,
                IsPrimaryKey = isPrimaryKey,
                IsIndexed = isIndexed,
                IsForeignKey = isForeignKey,
                Metadata = GetColumnMetadata(ordinal, isPrimaryKey, isIndexed, isForeignKey)
            });
        }

        return columns
            .OrderBy(column => column.Ordinal)
            .ToArray();
    }

    private static List<string> LoadTableNames(OleDbConnection connection)
    {
        var schemaTable = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, [null, null, null, "TABLE"])
            ?? new DataTable();
        var tables = new List<string>();

        foreach (DataRow row in schemaTable.Rows)
        {
            var tableName = GetString(row, "TABLE_NAME");
            if (string.IsNullOrWhiteSpace(tableName) || tableName.StartsWith("MSys", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            tables.Add(tableName);
        }

        return tables.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IReadOnlyDictionary<string, MicrosoftAccessDaoCatalog.DaoTableMetadata> TryLoadDaoTableMetadata(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return new Dictionary<string, MicrosoftAccessDaoCatalog.DaoTableMetadata>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            return MicrosoftAccessDaoCatalog.DiscoverObjects(filePath).Tables;
        }
        catch (InvalidOperationException)
        {
            return new Dictionary<string, MicrosoftAccessDaoCatalog.DaoTableMetadata>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static DataTable LoadColumnRows(OleDbConnection connection, string tableName)
    {
        return connection.GetOleDbSchemaTable(OleDbSchemaGuid.Columns, [null, null, tableName, null])
            ?? new DataTable();
    }

    private static HashSet<string> LoadPrimaryKeyColumns(OleDbConnection connection, string tableName)
    {
        try
        {
            var schemaTable = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Primary_Keys, [null, null, tableName])
                ?? new DataTable();
            return schemaTable.Rows.Cast<DataRow>()
                .Select(row => GetString(row, "COLUMN_NAME"))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (OleDbException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static HashSet<string> LoadIndexedColumns(OleDbConnection connection, string tableName)
    {
        try
        {
            var schemaTable = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Indexes, [null, null, tableName])
                ?? new DataTable();
            return schemaTable.Rows.Cast<DataRow>()
                .Select(row => GetString(row, "COLUMN_NAME"))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (OleDbException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static HashSet<string> LoadForeignKeyColumns(OleDbConnection connection, string tableName)
    {
        try
        {
            var schemaTable = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Foreign_Keys, [null, null, tableName])
                ?? new DataTable();
            return schemaTable.Rows.Cast<DataRow>()
                .Select(row => GetString(row, "FK_COLUMN_NAME"))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (OleDbException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static async Task<long> CountRowsAsync(
        OleDbConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {QuoteIdentifier(tableName)}";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    private static string GetOleDbDataType(DataRow row)
    {
        var nativeType = GetInt32(row, "DATA_TYPE");
        return Enum.IsDefined(typeof(OleDbType), nativeType)
            ? ((OleDbType)nativeType).ToString()
            : nativeType.ToString(CultureInfo.InvariantCulture);
    }

    private static string GetLengthDisplay(int? maxLength, int? precision, int? scale, string dataType)
    {
        if (IsCharacterType(dataType) && maxLength.HasValue)
        {
            return maxLength.Value.ToString(CultureInfo.InvariantCulture);
        }

        if ((dataType.Contains("Decimal", StringComparison.OrdinalIgnoreCase)
                || dataType.Contains("Numeric", StringComparison.OrdinalIgnoreCase))
            && precision.HasValue)
        {
            return scale.HasValue
                ? $"{precision.Value},{scale.Value}"
                : precision.Value.ToString(CultureInfo.InvariantCulture);
        }

        return string.Empty;
    }

    private static bool IsCharacterType(string dataType)
    {
        return dataType.Contains("Char", StringComparison.OrdinalIgnoreCase)
            || dataType.Contains("Text", StringComparison.OrdinalIgnoreCase)
            || dataType.Contains("WChar", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetColumnMetadata(int ordinal, bool isPrimaryKey, bool isIndexed, bool isForeignKey)
    {
        var metadata = new List<string> { $"Ordinal {ordinal}" };
        if (isPrimaryKey)
        {
            metadata.Add("Primary key");
        }
        if (isIndexed)
        {
            metadata.Add("Indexed");
        }
        if (isForeignKey)
        {
            metadata.Add("Foreign key");
        }

        return string.Join(", ", metadata);
    }

    private static string GetString(DataRow row, string columnName)
    {
        return row.Table.Columns.Contains(columnName) && row[columnName] != DBNull.Value
            ? Convert.ToString(row[columnName])?.TrimEnd() ?? string.Empty
            : string.Empty;
    }

    private static string? GetNullableString(DataRow row, string columnName)
    {
        var value = GetString(row, columnName);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static int GetInt32(DataRow row, string columnName)
    {
        if (!row.Table.Columns.Contains(columnName) || row[columnName] == DBNull.Value)
        {
            return 0;
        }

        var value = row[columnName];
        return value switch
        {
            int intValue => intValue,
            long longValue => longValue > int.MaxValue || longValue < int.MinValue ? 0 : (int)longValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            decimal decimalValue => decimalValue > int.MaxValue || decimalValue < int.MinValue ? 0 : (int)decimalValue,
            _ => Convert.ToInt32(value, CultureInfo.InvariantCulture)
        };
    }

    private static int? GetNullableInt32(DataRow row, string columnName)
    {
        if (!row.Table.Columns.Contains(columnName) || row[columnName] == DBNull.Value)
        {
            return null;
        }

        var value = Convert.ToInt64(row[columnName], CultureInfo.InvariantCulture);
        return value > int.MaxValue || value < int.MinValue ? null : (int?)Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static bool GetBoolean(DataRow row, string columnName)
    {
        if (!row.Table.Columns.Contains(columnName) || row[columnName] == DBNull.Value)
        {
            return true;
        }

        var value = row[columnName];
        return value switch
        {
            bool boolValue => boolValue,
            int intValue => intValue != 0,
            long longValue => longValue != 0,
            short shortValue => shortValue != 0,
            byte byteValue => byteValue != 0,
            decimal decimalValue => decimalValue != 0,
            _ => Convert.ToBoolean(value)
        };
    }
}
