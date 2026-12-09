using System.Globalization;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.Data.Sqlite;

namespace DatabaseProfiler.App.Services.Profiling;

internal static class SqliteTableProfilingService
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
            throw new InvalidOperationException("A SQLite database file path is required before profiling can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before profiling can run.");
        }

        try
        {
            var provider = new SqliteMetadataProvider();
            var availableTables = tables?.ToList()
                ?? (await provider.DiscoverTablesAsync(connection, databaseName, cancellationToken)).ToList();

            availableTables = availableTables
                .OrderBy(table => table.Name, StringComparer.OrdinalIgnoreCase)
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

            var columns = await provider.DiscoverColumnsAsync(
                connection,
                databaseName,
                selectedTable.SchemaName,
                selectedTable.Name,
                cancellationToken);

            await using var sqlConnection = await SqliteMetadataProvider.OpenConnectionAsync(connection, cancellationToken);

            var profiles = new List<ColumnProfileModel>(columns.Count);
            foreach (var column in columns.OrderBy(column => column.Ordinal))
            {
                try
                {
                    profiles.Add(await LoadColumnProfileAsync(sqlConnection, selectedTable.Name, column, cancellationToken));
                }
                catch (SqliteException ex)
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
                ServerName = SqliteConnectionBuilder.GetDisplayFileName(connection.ServerName),
                RowCount = resolvedRowCount,
                ProfileScope = "Full table",
                Tables = availableTables
            };
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException($"SQLite profiling failed: {ex.Message}", ex);
        }
    }

    private static async Task<ColumnProfileModel> LoadColumnProfileAsync(
        SqliteConnection sqlConnection,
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
                COALESCE(SUM(CASE WHEN {columnReference} IS NULL THEN 1 ELSE 0 END), 0) AS null_count,
                {(support.SupportsDistinct ? $"COUNT(DISTINCT {columnReference})" : "NULL")} AS distinct_count,
                {(support.SupportsMinMax ? $"MIN({columnReference})" : "NULL")} AS min_value,
                {(support.SupportsAverage ? $"AVG(CAST({columnReference} AS REAL))" : "NULL")} AS average_value,
                {(support.SupportsMinMax ? $"MAX({columnReference})" : "NULL")} AS max_value,
                NULL AS standard_deviation,
                {(support.SupportsCharacterLength ? $"MIN(LENGTH(CAST({columnReference} AS TEXT)))" : "NULL")} AS min_length,
                {(support.SupportsCharacterLength ? $"MAX(LENGTH(CAST({columnReference} AS TEXT)))" : "NULL")} AS max_length,
                {(support.SupportsCharacterLength ? $"AVG(LENGTH(CAST({columnReference} AS TEXT)))" : "NULL")} AS average_length,
                {(support.SupportsCharacterLength ? $"COALESCE(SUM(CASE WHEN CAST({columnReference} AS TEXT) = '' THEN 1 ELSE 0 END), 0)" : "NULL")} AS empty_string_count,
                {(support.SupportsCharacterLength ? $"COALESCE(SUM(CASE WHEN CAST({columnReference} AS TEXT) <> '' AND TRIM(CAST({columnReference} AS TEXT)) = '' THEN 1 ELSE 0 END), 0)" : "NULL")} AS whitespace_only_count,
                {(support.SupportsFrequency
                    ? $"""
                (
                    SELECT CAST(freq.value_text AS TEXT)
                    FROM (
                        SELECT CAST({columnReference} AS TEXT) AS value_text, COUNT(*) AS value_count
                        FROM {tableReference}
                        WHERE {columnReference} IS NOT NULL
                        GROUP BY {columnReference}
                        ORDER BY value_count DESC, value_text
                        LIMIT 1
                    ) freq
                )
                """
                    : "NULL")} AS most_frequent_value,
                {(support.SupportsFrequency
                    ? $"""
                (
                    SELECT freq.value_count
                    FROM (
                        SELECT COUNT(*) AS value_count, CAST({columnReference} AS TEXT) AS value_text
                        FROM {tableReference}
                        WHERE {columnReference} IS NOT NULL
                        GROUP BY {columnReference}
                        ORDER BY value_count DESC, value_text
                        LIMIT 1
                    ) freq
                )
                """
                    : "NULL")} AS most_frequent_count
            FROM {tableReference};
            """;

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
            StandardDeviation = string.Empty,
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

    private static SqliteMetricSupport GetMetricSupport(string dataType)
    {
        var normalized = GetBaseType(dataType);
        var supportsCharacterLength = normalized.Contains("CHAR", StringComparison.Ordinal)
            || normalized.Contains("TEXT", StringComparison.Ordinal)
            || normalized.Contains("CLOB", StringComparison.Ordinal);
        var supportsNumeric = normalized.Contains("INT", StringComparison.Ordinal)
            || normalized.Contains("NUM", StringComparison.Ordinal)
            || normalized.Contains("DEC", StringComparison.Ordinal)
            || normalized.Contains("REAL", StringComparison.Ordinal)
            || normalized.Contains("FLOA", StringComparison.Ordinal)
            || normalized.Contains("DOUB", StringComparison.Ordinal)
            || normalized.Contains("BOOL", StringComparison.Ordinal);
        var supportsBinary = normalized.Contains("BLOB", StringComparison.Ordinal);

        var supportsDistinct = !supportsBinary;
        var supportsMinMax = !supportsBinary;
        var supportsFrequency = !supportsBinary;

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
            unsupportedMetrics.Add("average");
        }

        var profileNote = unsupportedMetrics.Count == 0
            ? null
            : $"Type-aware profiling skipped unsupported metrics: {string.Join(", ", unsupportedMetrics)}.";

        return new SqliteMetricSupport(
            SupportsDistinct: supportsDistinct,
            SupportsFrequency: supportsFrequency,
            SupportsMinMax: supportsMinMax,
            SupportsAverage: supportsNumeric,
            SupportsCharacterLength: supportsCharacterLength,
            ProfileNote: profileNote);
    }

    private static string GetBaseType(string dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType))
        {
            return string.Empty;
        }

        var normalized = dataType.Trim().ToUpperInvariant();
        var parenIndex = normalized.IndexOf('(');
        return parenIndex > 0 ? normalized[..parenIndex].Trim() : normalized;
    }

    private static SchemaTableModel? ResolveSelectedTable(
        IReadOnlyList<SchemaTableModel> tables,
        string? selectedTableSchemaName,
        string? selectedTableName)
    {
        if (!string.IsNullOrWhiteSpace(selectedTableName))
        {
            var exactMatch = tables.FirstOrDefault(table =>
                string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(table.SchemaName ?? string.Empty, selectedTableSchemaName ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            if (exactMatch is not null)
            {
                return exactMatch;
            }

            return tables.FirstOrDefault(table =>
                string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private static long ReadLong(SqliteDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return 0L;
        }

        return Convert.ToInt64(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static long? ReadNullableLong(SqliteDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return Convert.ToInt64(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static int? ReadNullableInt(SqliteDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return Convert.ToInt32(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static decimal? ReadNullableDecimal(SqliteDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return Convert.ToDecimal(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static object? ReadValue(SqliteDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return reader.GetValue(ordinal);
    }

    private static string FormatValue(object? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        return value switch
        {
            double doubleValue => doubleValue.ToString("0.###", CultureInfo.InvariantCulture),
            float floatValue => floatValue.ToString("0.###", CultureInfo.InvariantCulture),
            decimal decimalValue => decimalValue.ToString("0.###", CultureInfo.InvariantCulture),
            DateTime dateTimeValue => dateTimeValue.ToString("u", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    private static DateTime? ReadNullableDateTime(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value is DateTime dateTime)
        {
            return dateTime;
        }

        if (value is string text
            && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static int? GetDateRangeDays(object? minValue, object? maxValue)
    {
        var minDate = ReadNullableDateTime(minValue);
        var maxDate = ReadNullableDateTime(maxValue);

        if (minDate is null || maxDate is null)
        {
            return null;
        }

        return (int)(maxDate.Value.Date - minDate.Value.Date).TotalDays;
    }

    private static bool IsTemporalType(string dataType)
    {
        var normalized = GetBaseType(dataType);
        return normalized.Contains("DATE", StringComparison.Ordinal)
            || normalized.Contains("TIME", StringComparison.Ordinal);
    }

    private static string QuoteIdentifier(string identifier)
    {
        return "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static ColumnProfileModel CreateFailedColumnProfile(SchemaColumnModel column, Exception ex)
    {
        return new ColumnProfileModel
        {
            Ordinal = column.Ordinal,
            Name = column.Name,
            DataType = column.DataType,
            ProfileNote = $"Profiling failed for this column: {ex.Message}"
        };
    }

    private sealed record SqliteMetricSupport(
        bool SupportsDistinct,
        bool SupportsFrequency,
        bool SupportsMinMax,
        bool SupportsAverage,
        bool SupportsCharacterLength,
        string? ProfileNote);
}
