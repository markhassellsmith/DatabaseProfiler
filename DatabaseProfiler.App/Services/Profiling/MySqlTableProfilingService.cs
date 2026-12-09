using System.Globalization;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using MySqlConnector;

namespace DatabaseProfiler.App.Services.Profiling;

internal static class MySqlTableProfilingService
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
            throw new InvalidOperationException("A server name is required before profiling can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before profiling can run.");
        }

        try
        {
            var availableTables = tables?.ToList()
                ?? (await MySqlTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken)).ToList();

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

            var columns = await MySqlTableAndColumnDiscovery.LoadColumnsAsync(
                connection,
                databaseName,
                selectedTable.SchemaName,
                selectedTable.Name,
                cancellationToken);

            var connectionString = MySqlMetadataProvider.BuildConnectionString(connection, databaseName);
            await using var sqlConnection = new MySqlConnection(connectionString);
            await sqlConnection.OpenAsync(cancellationToken);

            var profiles = new List<ColumnProfileModel>(columns.Count);
            foreach (var column in columns.OrderBy(column => column.Ordinal))
            {
                try
                {
                    profiles.Add(await LoadColumnProfileAsync(
                        sqlConnection,
                        selectedTable.SchemaName,
                        selectedTable.Name,
                        column,
                        cancellationToken));
                }
                catch (MySqlException ex)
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
        catch (MySqlException ex)
        {
            throw new InvalidOperationException($"MySQL profiling failed: {ex.Message}", ex);
        }
    }

    private static async Task<ColumnProfileModel> LoadColumnProfileAsync(
        MySqlConnection sqlConnection,
        string schemaName,
        string tableName,
        SchemaColumnModel column,
        CancellationToken cancellationToken)
    {
        var tableReference = $"{QuoteIdentifier(schemaName)}.{QuoteIdentifier(tableName)}";
        var columnReference = QuoteIdentifier(column.Name);
        var support = GetMetricSupport(column.DataType);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                COUNT(*) AS total_rows,
                COALESCE(SUM(CASE WHEN {columnReference} IS NULL THEN 1 ELSE 0 END), 0) AS null_count,
                {(support.SupportsDistinct ? $"COUNT(DISTINCT {columnReference})" : "NULL")} AS distinct_count,
                {(support.SupportsMinMax ? $"MIN({columnReference})" : "NULL")} AS min_value,
                {(support.SupportsAverage ? $"AVG({columnReference})" : "NULL")} AS average_value,
                {(support.SupportsMinMax ? $"MAX({columnReference})" : "NULL")} AS max_value,
                {(support.SupportsStandardDeviation ? $"STDDEV_POP({columnReference})" : "NULL")} AS standard_deviation,
                {(support.SupportsCharacterLength ? $"MIN(CHAR_LENGTH({columnReference}))" : "NULL")} AS min_length,
                {(support.SupportsCharacterLength ? $"MAX(CHAR_LENGTH({columnReference}))" : "NULL")} AS max_length,
                {(support.SupportsCharacterLength ? $"AVG(CHAR_LENGTH({columnReference}))" : "NULL")} AS average_length,
                {(support.SupportsCharacterLength ? $"COALESCE(SUM(CASE WHEN {columnReference} = '' THEN 1 ELSE 0 END), 0)" : "NULL")} AS empty_string_count,
                {(support.SupportsCharacterLength ? $"COALESCE(SUM(CASE WHEN {columnReference} <> '' AND TRIM({columnReference}) = '' THEN 1 ELSE 0 END), 0)" : "NULL")} AS whitespace_only_count,
                {(support.SupportsFrequency
                    ? $"""
                (
                    SELECT CAST(f.value_text AS CHAR)
                    FROM (
                        SELECT CAST({columnReference} AS CHAR) AS value_text, COUNT(*) AS value_count
                        FROM {tableReference}
                        WHERE {columnReference} IS NOT NULL
                        GROUP BY {columnReference}
                        ORDER BY value_count DESC, value_text
                        LIMIT 1
                    ) f
                )
                """
                    : "NULL")} AS most_frequent_value,
                {(support.SupportsFrequency
                    ? $"""
                (
                    SELECT f.value_count
                    FROM (
                        SELECT COUNT(*) AS value_count
                        FROM {tableReference}
                        WHERE {columnReference} IS NOT NULL
                        GROUP BY {columnReference}
                        ORDER BY value_count DESC, CAST({columnReference} AS CHAR)
                        LIMIT 1
                    ) f
                )
                """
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
            MinDateValue = IsTemporalType(column.DataType) ? minRawValue as DateTime? : null,
            MaxDateValue = IsTemporalType(column.DataType) ? maxRawValue as DateTime? : null,
            DateRangeDays = IsTemporalType(column.DataType) ? GetDateRangeDays(minRawValue, maxRawValue) : null,
            ProfileNote = support.ProfileNote
        };
    }

    private static MySqlMetricSupport GetMetricSupport(string dataType)
    {
        var normalized = GetBaseType(dataType);
        var supportsCharacterLength = normalized is "char" or "varchar" or "tinytext" or "text" or "mediumtext" or "longtext" or "enum" or "set";
        var supportsNumeric = normalized is "tinyint" or "smallint" or "mediumint" or "int" or "integer" or "bigint" or "decimal" or "numeric" or "float" or "double" or "real" or "bit";
        var supportsTemporal = normalized is "date" or "datetime" or "timestamp";
        var supportsEquality = normalized is not "json" and not "geometry" and not "point" and not "linestring" and not "polygon" and not "multipoint" and not "multilinestring" and not "multipolygon" and not "geometrycollection";
        var supportsOrdering = supportsEquality && normalized is not "blob" and not "tinyblob" and not "mediumblob" and not "longblob";

        var unsupportedMetrics = new List<string>();
        if (!supportsEquality)
        {
            unsupportedMetrics.Add("distinct/frequency values");
        }
        if (!supportsOrdering)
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

        return new MySqlMetricSupport(
            supportsEquality,
            supportsEquality,
            supportsOrdering || supportsCharacterLength || supportsNumeric || supportsTemporal,
            supportsNumeric,
            supportsNumeric,
            supportsCharacterLength,
            profileNote);
    }

    private static string GetBaseType(string dataType)
    {
        var normalized = dataType.Trim().ToLowerInvariant();
        var typeEnd = normalized.IndexOfAny(['(', ' ']);
        return typeEnd >= 0 ? normalized[..typeEnd] : normalized;
    }

    private static bool IsTemporalType(string dataType)
    {
        return GetBaseType(dataType) is "date" or "datetime" or "timestamp";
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

    private static ColumnProfileModel CreateFailedColumnProfile(SchemaColumnModel column, MySqlException ex)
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
        return minValue is DateTime minDate && maxValue is DateTime maxDate
            ? (int)(maxDate.Date - minDate.Date).TotalDays
            : null;
    }

    private static long ReadLong(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return 0L;
        }

        return Convert.ToInt64(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static object? ReadValue(MySqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal);
    }

    private static int? ReadNullableInt(MySqlDataReader reader, string columnName)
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

    private static long? ReadNullableLong(MySqlDataReader reader, string columnName)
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

    private static decimal? ReadNullableDecimal(MySqlDataReader reader, string columnName)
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

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            TimeSpan timeSpan => timeSpan.ToString(),
            decimal decimalValue => decimalValue.ToString(CultureInfo.InvariantCulture),
            double doubleValue => doubleValue.ToString(CultureInfo.InvariantCulture),
            float floatValue => floatValue.ToString(CultureInfo.InvariantCulture),
            byte[] bytes => Convert.ToBase64String(bytes),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"`{identifier.Replace("`", "``")}`";
    }

    private readonly record struct MySqlMetricSupport(
        bool SupportsDistinct,
        bool SupportsFrequency,
        bool SupportsMinMax,
        bool SupportsAverage,
        bool SupportsStandardDeviation,
        bool SupportsCharacterLength,
        string? ProfileNote);
}
