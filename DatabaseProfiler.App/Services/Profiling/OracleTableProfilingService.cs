using System.Globalization;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace DatabaseProfiler.App.Services.Profiling;

internal static class OracleTableProfilingService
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
                ?? (await OracleTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken)).ToList();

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

            var columns = await OracleTableAndColumnDiscovery.LoadColumnsAsync(
                connection,
                databaseName,
                selectedTable.SchemaName,
                selectedTable.Name,
                cancellationToken);

            var connectionString = OracleMetadataProvider.BuildConnectionString(connection, databaseName);
            await using var sqlConnection = new OracleConnection(connectionString);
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
                catch (OracleException ex)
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
        catch (OracleException ex)
        {
            throw new InvalidOperationException($"Oracle profiling failed: {ex.Message}", ex);
        }
    }

    private static async Task<ColumnProfileModel> LoadColumnProfileAsync(
        OracleConnection sqlConnection,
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
                {(support.SupportsStandardDeviation ? $"STDDEV(CAST({columnReference} AS NUMBER(10,0)))" : "NULL")} AS standard_deviation,
                {(support.SupportsCharacterLength ? $"MIN(LENGTH({columnReference}))" : "NULL")} AS min_length,
                {(support.SupportsCharacterLength ? $"MAX(LENGTH({columnReference}))" : "NULL")} AS max_length,
                {(support.SupportsCharacterLength ? $"AVG(LENGTH({columnReference}))" : "NULL")} AS average_length,
                {(support.SupportsCharacterLength ? "SUM(0)" : "NULL")} AS empty_string_count,
                {(support.SupportsCharacterLength
                    ? $"COALESCE(SUM(CASE WHEN {columnReference} IS NOT NULL AND TRIM({columnReference}) IS NULL THEN 1 ELSE 0 END), 0)"
                    : "NULL")} AS whitespace_only_count
            FROM {tableReference}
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
        var minRawValue = ReadValue(reader, "min_value", schemaName, tableName, column.Name);
        var maxRawValue = ReadValue(reader, "max_value", schemaName, tableName, column.Name);
        var averageRawValue = ReadValue(reader, "average_value", schemaName, tableName, column.Name);
        var standardDeviationRawValue = ReadValue(reader, "standard_deviation", schemaName, tableName, column.Name);
        var minLength = support.SupportsCharacterLength ? ReadNullableInt(reader, "min_length") : null;
        var maxLength = support.SupportsCharacterLength ? ReadNullableInt(reader, "max_length") : null;
        var averageLength = support.SupportsCharacterLength ? ReadNullableDecimal(reader, "average_length") : null;
        var emptyStringCount = support.SupportsCharacterLength ? ReadNullableLong(reader, "empty_string_count") : null;
        var whitespaceOnlyCount = support.SupportsCharacterLength ? ReadNullableLong(reader, "whitespace_only_count") : null;

        await reader.DisposeAsync();

        object? mostFrequentValue = null;
        var mostFrequentCount = 0L;
        if (support.SupportsFrequency)
        {
            (mostFrequentValue, mostFrequentCount) = await LoadMostFrequentValueAsync(
                sqlConnection,
                tableReference,
                columnReference,
                cancellationToken);
        }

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
            AverageValue = support.SupportsAverage ? FormatValue(averageRawValue) : string.Empty,
            StandardDeviation = support.SupportsStandardDeviation ? FormatValue(standardDeviationRawValue) : string.Empty,
            MostFrequentValue = support.SupportsFrequency ? FormatValue(mostFrequentValue) : string.Empty,
            MostFrequentCount = support.SupportsFrequency && mostFrequentCount > 0
                ? mostFrequentCount.ToString(CultureInfo.InvariantCulture)
                : string.Empty,
            MostFrequentPercent = support.SupportsFrequency && totalRows != 0 && mostFrequentCount != 0
                ? $"{(mostFrequentCount * 100m / totalRows):0.0}%"
                : string.Empty,
            MinLength = minLength,
            MaxLengthObserved = maxLength,
            AverageLength = averageLength,
            EmptyStringCount = emptyStringCount,
            WhitespaceOnlyCount = whitespaceOnlyCount,
            MinDateValue = IsTemporalType(column.DataType) ? ReadNullableDateTime(minRawValue) : null,
            MaxDateValue = IsTemporalType(column.DataType) ? ReadNullableDateTime(maxRawValue) : null,
            DateRangeDays = IsTemporalType(column.DataType) ? GetDateRangeDays(minRawValue, maxRawValue) : null,
            ProfileNote = support.ProfileNote
        };
    }

    private static async Task<(object? Value, long Count)> LoadMostFrequentValueAsync(
        OracleConnection sqlConnection,
        string tableReference,
        string columnReference,
        CancellationToken cancellationToken)
    {
        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            WITH value_frequency AS (
                SELECT SUBSTR(TO_CHAR({columnReference}), 1, 4000) AS value_text,
                       COUNT(*) AS value_count
                FROM {tableReference}
                WHERE {columnReference} IS NOT NULL
                GROUP BY SUBSTR(TO_CHAR({columnReference}), 1, 4000)
            ), ranked_frequency AS (
                SELECT value_text,
                       value_count,
                       ROW_NUMBER() OVER (ORDER BY value_count DESC, value_text) AS rank_number
                FROM value_frequency
            )
            SELECT value_text, value_count
            FROM ranked_frequency
            WHERE rank_number = 1
            """;
        command.CommandTimeout = 300;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return (null, 0L);
        }

        return (ReadValue(reader, "value_text"), ReadLong(reader, "value_count"));
    }

    private static OracleMetricSupport GetMetricSupport(string dataType)
    {
        var normalized = GetBaseType(dataType);

        var supportsCharacterLength = normalized is "CHAR" or "NCHAR" or "VARCHAR2" or "NVARCHAR2";
        var supportsNumeric = normalized is "NUMBER" or "FLOAT" or "BINARY_FLOAT" or "BINARY_DOUBLE" or "DECIMAL" or "NUMERIC" or "INTEGER";
        var supportsTemporal = normalized is "DATE" || normalized.StartsWith("TIMESTAMP", StringComparison.Ordinal);
        var supportsDistinct = normalized is not "BLOB" and not "CLOB" and not "NCLOB" and not "LONG" and not "LONG RAW" and not "BFILE" and not "XMLTYPE" and not "RAW";
        var supportsMinMax = supportsDistinct;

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

        return new OracleMetricSupport(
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
        var typeEnd = normalized.IndexOf('(');
        if (typeEnd >= 0)
        {
            normalized = normalized[..typeEnd].Trim();
        }

        return normalized;
    }

    private static bool IsTemporalType(string dataType)
    {
        var baseType = GetBaseType(dataType);
        return baseType is "DATE" || baseType.StartsWith("TIMESTAMP", StringComparison.Ordinal);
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
            var nameMatch = tables.FirstOrDefault(table => string.Equals(table.Name, selectedTableName, StringComparison.OrdinalIgnoreCase));
            if (nameMatch is not null)
            {
                return nameMatch;
            }
        }

        return tables.FirstOrDefault();
    }

    private static ColumnProfileModel CreateFailedColumnProfile(SchemaColumnModel column, OracleException ex)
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

    private static long ReadLong(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return 0L;
        }

        return reader.GetOracleDecimal(ordinal).IsNull ? 0L : (long)reader.GetOracleDecimal(ordinal);
    }

    private static object? ReadValue(OracleDataReader reader, string columnName, string? schemaName = null, string? tableName = null, string? sourceColumnName = null)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        try
        {
            return reader.GetValue(ordinal);
        }
        catch (OverflowException ex)
        {
            var dataTypeName = reader.GetDataTypeName(ordinal);
            var fieldTypeName = reader.GetFieldType(ordinal)?.Name ?? "Unknown";
            var tableInfo = !string.IsNullOrEmpty(schemaName) && !string.IsNullOrEmpty(tableName)
                ? $"{schemaName}.{tableName}"
                : "unknown table";
            var columnInfo = !string.IsNullOrEmpty(sourceColumnName) ? sourceColumnName : columnName;
            System.Diagnostics.Debug.WriteLine(
                $"[OracleProfiler] OverflowException reading metric '{columnName}' for column '{columnInfo}' " +
                $"in table {tableInfo} " +
                $"(OracleType: {dataTypeName}, CLRType: {fieldTypeName}). " +
                $"Exception: {ex.Message}");
            return null;
        }
    }

    private static int? ReadNullableInt(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var oracleDecimal = reader.GetOracleDecimal(ordinal);
        if (oracleDecimal.IsNull)
        {
            return null;
        }

        var value = (decimal)oracleDecimal;
        return value > int.MaxValue || value < int.MinValue ? null : (int?)value;
    }

    private static long? ReadNullableLong(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var oracleDecimal = reader.GetOracleDecimal(ordinal);
        if (oracleDecimal.IsNull)
        {
            return null;
        }

        var value = (decimal)oracleDecimal;
        return value > long.MaxValue || value < long.MinValue ? null : (long?)value;
    }

    private static decimal? ReadNullableDecimal(OracleDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        try
        {
            return (decimal?)reader.GetOracleDecimal(ordinal);
        }
        catch (OverflowException)
        {
            // If Oracle NUMBER is out of decimal range, try converting via double
            try
            {
                var doubleValue = reader.GetDouble(ordinal);
                return doubleValue > (double)decimal.MaxValue || doubleValue < (double)decimal.MinValue ? null : (decimal?)doubleValue;
            }
            catch
            {
                return null;
            }
        }
        catch
        {
            return null;
        }
    }

    private static DateTime? ReadNullableDateTime(object? value)
    {
        return value switch
        {
            DateTime dateTime => dateTime,
            DateTimeOffset dateTimeOffset => dateTimeOffset.DateTime,
            OracleDate oracleDate => oracleDate.IsNull ? null : oracleDate.Value,
            OracleTimeStamp oracleTimeStamp => oracleTimeStamp.IsNull ? null : oracleTimeStamp.Value,
            OracleTimeStampLTZ oracleTimeStampLtz => oracleTimeStampLtz.IsNull ? null : oracleTimeStampLtz.Value,
            OracleTimeStampTZ oracleTimeStampTz => oracleTimeStampTz.IsNull ? null : oracleTimeStampTz.Value,
            _ => null
        };
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            OracleDate oracleDate => oracleDate.IsNull ? string.Empty : oracleDate.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            OracleTimeStamp oracleTimeStamp => oracleTimeStamp.IsNull ? string.Empty : oracleTimeStamp.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            OracleTimeStampLTZ oracleTimeStampLtz => oracleTimeStampLtz.IsNull ? string.Empty : oracleTimeStampLtz.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            OracleTimeStampTZ oracleTimeStampTz => oracleTimeStampTz.IsNull ? string.Empty : oracleTimeStampTz.Value.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            decimal decimalValue => decimalValue.ToString(CultureInfo.InvariantCulture),
            double doubleValue => doubleValue.ToString(CultureInfo.InvariantCulture),
            float floatValue => floatValue.ToString(CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private readonly record struct OracleMetricSupport(
        bool SupportsDistinct,
        bool SupportsFrequency,
        bool SupportsMinMax,
        bool SupportsAverage,
        bool SupportsStandardDeviation,
        bool SupportsCharacterLength,
        string? ProfileNote);
}
