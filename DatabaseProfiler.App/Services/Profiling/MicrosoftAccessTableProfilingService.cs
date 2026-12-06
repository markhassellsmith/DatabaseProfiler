using System.Globalization;
using System.Data.OleDb;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;

namespace DatabaseProfiler.App.Services.Profiling;

internal static class MicrosoftAccessTableProfilingService
{
    public static async Task<ProfilingViewModel> ProfileTableAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<SchemaTableModel>? tables,
        string? selectedTableSchemaName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A Microsoft Access file path is required before profiling can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before profiling can run.");
        }

        try
        {
            await using var sqlConnection = await MicrosoftAccessMetadataProvider.OpenConnectionAsync(connection, cancellationToken);

            var availableTables = tables?.ToList()
                ?? (await MicrosoftAccessTableAndColumnDiscovery.LoadTablesAsync(sqlConnection, cancellationToken)).ToList();

            availableTables = availableTables
                .OrderBy(table => table.SchemaName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(table => table.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var selectedTable = ResolveSelectedTable(availableTables, selectedTableSchemaName, selectedTableName)
                ?? availableTables.FirstOrDefault();
            if (selectedTable is null)
            {
                return new ProfilingViewModel
                {
                    DatabaseName = databaseName,
                    ServerName = connection.ServerName,
                    Tables = availableTables
                };
            }

            var columns = MicrosoftAccessTableAndColumnDiscovery.LoadColumns(sqlConnection, selectedTable.Name);

            var profiles = new List<ColumnProfileModel>(columns.Count);
            foreach (var column in columns.OrderBy(column => column.Ordinal))
            {
                try
                {
                    profiles.Add(await LoadColumnProfileAsync(
                        sqlConnection,
                        selectedTable.Name,
                        column,
                        cancellationToken));
                }
                catch (OleDbException ex)
                {
                    profiles.Add(CreateFailedColumnProfile(column, ex));
                }
                catch (InvalidOperationException ex)
                {
                    profiles.Add(CreateFailedColumnProfile(column, ex));
                }
            }

            var resolvedRowCount = profiles.FirstOrDefault(profile => profile.RowsProfiled.HasValue)?.RowsProfiled
                ?? selectedTable.RowCount;

            return new ProfilingViewModel
            {
                DatabaseName = databaseName,
                Columns = profiles,
                SelectedTableName = selectedTable.Name,
                SelectedTableSchemaName = selectedTable.SchemaName,
                ServerName = connection.ServerName,
                RowCount = resolvedRowCount,
                ProfileScope = "Full table",
                Tables = availableTables
            };
        }
        catch (OleDbException ex)
        {
            throw new InvalidOperationException($"Microsoft Access profiling failed: {ex.Message}", ex);
        }
    }

    private static async Task<ColumnProfileModel> LoadColumnProfileAsync(
        OleDbConnection sqlConnection,
        string tableName,
        SchemaColumnModel column,
        CancellationToken cancellationToken)
    {
        var tableReference = QuoteIdentifier(tableName);
        var columnReference = QuoteIdentifier(column.Name);
        var support = GetMetricSupport(column.DataType);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                COUNT(*) AS total_rows,
                SUM(IIF({columnReference} IS NULL, 1, 0)) AS null_count,
                {(support.SupportsDistinct ? $"(SELECT COUNT(*) FROM (SELECT DISTINCT {columnReference} FROM {tableReference} WHERE {columnReference} IS NOT NULL) AS distinct_values)" : "NULL")} AS distinct_count,
                {(support.SupportsMinMax ? $"MIN({columnReference})" : "NULL")} AS min_value,
                {(support.SupportsAverage ? $"AVG({columnReference})" : "NULL")} AS average_value,
                {(support.SupportsMinMax ? $"MAX({columnReference})" : "NULL")} AS max_value,
                {(support.SupportsStandardDeviation ? $"STDEV({columnReference})" : "NULL")} AS standard_deviation,
                {(support.SupportsCharacterLength ? $"(SELECT MIN(LEN(CSTR({columnReference}))) FROM {tableReference} AS c1 WHERE c1.{columnReference} IS NOT NULL)" : "NULL")} AS min_length,
                {(support.SupportsCharacterLength ? $"(SELECT MAX(LEN(CSTR({columnReference}))) FROM {tableReference} AS c2 WHERE c2.{columnReference} IS NOT NULL)" : "NULL")} AS max_length,
                {(support.SupportsCharacterLength ? $"(SELECT AVG(LEN(CSTR({columnReference}))) FROM {tableReference} AS c3 WHERE c3.{columnReference} IS NOT NULL)" : "NULL")} AS average_length,
                {(support.SupportsCharacterLength ? $"(SELECT COUNT(*) FROM {tableReference} AS c4 WHERE c4.{columnReference} IS NOT NULL AND CSTR(c4.{columnReference}) = '')" : "NULL")} AS empty_string_count,
                {(support.SupportsCharacterLength ? $"(SELECT COUNT(*) FROM {tableReference} AS c5 WHERE c5.{columnReference} IS NOT NULL AND CSTR(c5.{columnReference}) <> '' AND TRIM(CSTR(c5.{columnReference})) = '')" : "NULL")} AS whitespace_only_count,
                {(support.SupportsFrequency
                    ? $"(SELECT TOP 1 CSTR(c6.{columnReference}) FROM {tableReference} AS c6 WHERE c6.{columnReference} IS NOT NULL GROUP BY c6.{columnReference} ORDER BY COUNT(*) DESC, CSTR(c6.{columnReference}))"
                    : "NULL")} AS most_frequent_value,
                {(support.SupportsFrequency
                    ? $"(SELECT TOP 1 COUNT(*) FROM {tableReference} AS c7 WHERE c7.{columnReference} IS NOT NULL GROUP BY c7.{columnReference} ORDER BY COUNT(*) DESC, CSTR(c7.{columnReference}))"
                    : "NULL")} AS most_frequent_count
            FROM {tableReference};
            """;
        command.CommandTimeout = 300;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new ColumnProfileModel
            {
                Ordinal = column.Ordinal,
                Name = column.Name,
                DataType = column.DataType,
                ProfileNote = support.ProfileNote
            };
        }

        var totalRows = ReadLong(reader, "total_rows");
        var nullCount = ReadLong(reader, "null_count");
        var distinctCount = ReadLong(reader, "distinct_count");
        var mostFrequentCount = ReadLong(reader, "most_frequent_count");
        var minRawValue = ReadValue(reader, "min_value");
        var maxRawValue = ReadValue(reader, "max_value");

        return new ColumnProfileModel
        {
            Ordinal = column.Ordinal,
            Name = column.Name,
            DataType = column.DataType,
            RowsProfiled = totalRows,
            NullCount = nullCount.ToString(CultureInfo.InvariantCulture),
            NullPercent = totalRows == 0 ? string.Empty : $"{(nullCount * 100m / totalRows):0.0}%",
            CountDistinct = support.SupportsDistinct ? distinctCount.ToString(CultureInfo.InvariantCulture) : string.Empty,
            DistinctPercent = support.SupportsDistinct && totalRows != 0 ? $"{(distinctCount * 100m / totalRows):0.0}%" : string.Empty,
            MinValue = support.SupportsMinMax ? FormatValue(minRawValue) : string.Empty,
            MaxValue = support.SupportsMinMax ? FormatValue(maxRawValue) : string.Empty,
            AverageValue = support.SupportsAverage ? FormatValue(ReadValue(reader, "average_value")) : string.Empty,
            StandardDeviation = support.SupportsStandardDeviation ? FormatValue(ReadValue(reader, "standard_deviation")) : string.Empty,
            MostFrequentValue = support.SupportsFrequency ? FormatValue(ReadValue(reader, "most_frequent_value")) : string.Empty,
            MostFrequentCount = support.SupportsFrequency && mostFrequentCount > 0
                ? mostFrequentCount.ToString(CultureInfo.InvariantCulture)
                : string.Empty,
            MostFrequentPercent = support.SupportsFrequency && totalRows != 0 && mostFrequentCount != 0
                ? $"{(mostFrequentCount * 100m / totalRows):0.0}%"
                : string.Empty,
            MinLength = support.SupportsCharacterLength ? ReadNullableInt(reader, "min_length") : null,
            MaxLengthObserved = support.SupportsCharacterLength ? ReadNullableInt(reader, "max_length") : null,
            AverageLength = support.SupportsCharacterLength ? ReadNullableDecimal(reader, "average_length") : null,
            EmptyStringCount = support.SupportsCharacterLength ? ReadNullableLong(reader, "empty_string_count") : null,
            WhitespaceOnlyCount = support.SupportsCharacterLength ? ReadNullableLong(reader, "whitespace_only_count") : null,
            MinDateValue = IsTemporalType(column.DataType) ? ReadNullableDateTime(minRawValue) : null,
            MaxDateValue = IsTemporalType(column.DataType) ? ReadNullableDateTime(maxRawValue) : null,
            DateRangeDays = IsTemporalType(column.DataType) ? GetDateRangeDays(minRawValue, maxRawValue) : null,
            ProfileNote = support.ProfileNote
        };
    }

    private static AccessMetricSupport GetMetricSupport(string dataType)
    {
        var normalized = GetBaseType(dataType);
        var supportsCharacterLength = normalized is "CHAR" or "WCHAR" or "VARCHAR" or "VARWCHAR" or "LONGVARCHAR" or "LONGVARWCHAR" or "BSTR";
        var supportsNumeric = normalized is "TINYINT" or "SMALLINT" or "INTEGER" or "BIGINT" or "UNSIGNEDTINYINT" or "UNSIGNEDSMALLINT" or "UNSIGNEDINT" or "UNSIGNEDBIGINT" or "SINGLE" or "DOUBLE" or "DECIMAL" or "NUMERIC" or "CURRENCY" or "VARNUMERIC";
        var supportsTemporal = normalized is "DATE" or "DBDATE" or "DBTIME" or "DBTIMESTAMP" or "FILETIME";
        var supportsBinary = normalized is "BINARY" or "VARBINARY" or "LONGVARBINARY";
        var isMemoLike = normalized is "LONGVARCHAR" or "LONGVARWCHAR";
        var supportsDistinct = !supportsBinary && !isMemoLike;
        var supportsMinMax = !supportsBinary && !isMemoLike;

        var unsupportedMetrics = new List<string>();
        if (!supportsDistinct)
        {
            unsupportedMetrics.Add("distinct/frequency values");
        }

        if (!supportsMinMax)
        {
            unsupportedMetrics.Add("min/max");
        }

        if (!supportsNumeric)
        {
            unsupportedMetrics.Add("average/stddev");
        }

        var profileNote = unsupportedMetrics.Count == 0
            ? null
            : $"Type-aware profiling skipped unsupported metrics: {string.Join(", ", unsupportedMetrics)}.";

        return new AccessMetricSupport(
            SupportsDistinct: supportsDistinct,
            SupportsFrequency: supportsDistinct,
            SupportsMinMax: supportsMinMax || supportsNumeric || supportsTemporal,
            SupportsAverage: supportsNumeric,
            SupportsStandardDeviation: supportsNumeric,
            SupportsCharacterLength: supportsCharacterLength,
            ProfileNote: profileNote);
    }

    private static string GetBaseType(string dataType)
    {
        var normalized = dataType.Trim().ToUpperInvariant();
        var typeEnd = normalized.IndexOfAny(['(', ' ']);
        return typeEnd >= 0 ? normalized[..typeEnd] : normalized;
    }

    private static bool IsTemporalType(string dataType)
    {
        return GetBaseType(dataType) is "DATE" or "DBDATE" or "DBTIME" or "DBTIMESTAMP" or "FILETIME";
    }

    private static SchemaTableModel? ResolveSelectedTable(
        IReadOnlyList<SchemaTableModel> tables,
        string? selectedTableSchemaName,
        string? selectedTableName)
    {
        if (!string.IsNullOrWhiteSpace(selectedTableSchemaName) && !string.IsNullOrWhiteSpace(selectedTableName))
        {
            var exactMatch = tables.FirstOrDefault(table =>
                string.Equals(table.SchemaName, selectedTableSchemaName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase));

            if (exactMatch is not null)
            {
                return exactMatch;
            }
        }

        if (!string.IsNullOrWhiteSpace(selectedTableName))
        {
            return tables.FirstOrDefault(table => string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase));
        }

        return tables.FirstOrDefault();
    }

    private static ColumnProfileModel CreateFailedColumnProfile(SchemaColumnModel column, Exception ex)
    {
        return new ColumnProfileModel
        {
            Ordinal = column.Ordinal,
            Name = column.Name,
            DataType = column.DataType,
            ProfileNote = $"Profiling skipped for this column: {ex.Message}"
        };
    }

    private static int? GetDateRangeDays(object? minValue, object? maxValue)
    {
        var minDate = ReadNullableDateTime(minValue);
        var maxDate = ReadNullableDateTime(maxValue);

        return minDate.HasValue && maxDate.HasValue
            ? (int)(maxDate.Value.Date - minDate.Value.Date).TotalDays
            : null;
    }

    private static long ReadLong(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? 0L : Convert.ToInt64(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static object? ReadValue(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal);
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
            short shortValue => shortValue,
            long longValue => longValue > int.MaxValue || longValue < int.MinValue ? null : (int?)longValue,
            decimal decimalValue => decimalValue > int.MaxValue || decimalValue < int.MinValue ? null : (int?)decimalValue,
            double doubleValue => doubleValue > int.MaxValue || doubleValue < int.MinValue ? null : (int?)doubleValue,
            float floatValue => floatValue > int.MaxValue || floatValue < int.MinValue ? null : (int?)floatValue,
            _ => Convert.ToInt32(value, CultureInfo.InvariantCulture)
        };
    }

    private static long? ReadNullableLong(System.Data.Common.DbDataReader reader, string columnName)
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
            decimal decimalValue => decimalValue > long.MaxValue || decimalValue < long.MinValue ? null : (long?)decimalValue,
            double doubleValue => doubleValue > long.MaxValue || doubleValue < long.MinValue ? null : (long?)doubleValue,
            float floatValue => floatValue > long.MaxValue || floatValue < long.MinValue ? null : (long?)floatValue,
            _ => Convert.ToInt64(value, CultureInfo.InvariantCulture)
        };
    }

    private static decimal? ReadNullableDecimal(System.Data.Common.DbDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            decimal decimalValue => decimalValue,
            double doubleValue => doubleValue > (double)decimal.MaxValue || doubleValue < (double)decimal.MinValue ? null : (decimal?)doubleValue,
            float floatValue => floatValue > (float)decimal.MaxValue || floatValue < (float)decimal.MinValue ? null : (decimal?)floatValue,
            int intValue => intValue,
            long longValue => longValue,
            short shortValue => shortValue,
            _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture)
        };
    }

    private static DateTime? ReadNullableDateTime(object? value)
    {
        return value switch
        {
            DateTime dateTime => dateTime,
            DateTimeOffset dateTimeOffset => dateTimeOffset.DateTime,
            _ => null
        };
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            decimal decimalValue => decimalValue.ToString("0.####", CultureInfo.InvariantCulture),
            double doubleValue => doubleValue.ToString("0.####", CultureInfo.InvariantCulture),
            float floatValue => floatValue.ToString("0.####", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    private sealed record AccessMetricSupport(
        bool SupportsDistinct,
        bool SupportsFrequency,
        bool SupportsMinMax,
        bool SupportsAverage,
        bool SupportsStandardDeviation,
        bool SupportsCharacterLength,
        string? ProfileNote);
}
