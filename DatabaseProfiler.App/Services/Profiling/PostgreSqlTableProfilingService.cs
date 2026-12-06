using System.Globalization;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Npgsql;

namespace DatabaseProfiler.App.Services.Profiling;

internal static class PostgreSqlTableProfilingService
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
                ?? (await PostgreSqlTableAndColumnDiscovery.LoadTablesAsync(connection, databaseName, cancellationToken)).ToList();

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

            var columns = await PostgreSqlTableAndColumnDiscovery.LoadColumnsAsync(
                connection,
                databaseName,
                selectedTable.SchemaName,
                selectedTable.Name,
                cancellationToken);

            var connectionString = PostgreSqlMetadataProvider.BuildConnectionString(connection, databaseName);
            await using var sqlConnection = new NpgsqlConnection(connectionString);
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
                catch (NpgsqlException ex)
                {
                    profiles.Add(CreateFailedColumnProfile(column, ex));
                }
            }

            var resolvedRowCount = profiles.FirstOrDefault(profile => profile.RowsProfiled.HasValue)?.RowsProfiled ?? selectedTable.RowCount;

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
        catch (NpgsqlException ex)
        {
            throw new InvalidOperationException($"PostgreSQL profiling failed: {ex.Message}", ex);
        }
    }

    private static async Task<ColumnProfileModel> LoadColumnProfileAsync(
        NpgsqlConnection sqlConnection,
        string schemaName,
        string tableName,
        SchemaColumnModel column,
        CancellationToken cancellationToken)
    {
        var tableReference = $"{QuoteIdentifier(schemaName)}.{QuoteIdentifier(tableName)}";
        var columnReference = QuoteIdentifier(column.Name);

        var metricSupport = await ResolveMetricSupportAsync(sqlConnection, column, cancellationToken);

        await using var command = sqlConnection.CreateCommand();
        command.CommandText = $"""
            SELECT
                COUNT(*)::bigint AS total_rows,
                COALESCE(SUM(CASE WHEN {columnReference} IS NULL THEN 1 ELSE 0 END), 0)::bigint AS null_count,
                {(metricSupport.SupportsDistinct ? $"COUNT(DISTINCT {columnReference})::bigint" : "NULL::bigint")} AS distinct_count,
                {(metricSupport.SupportsMinMax ? $"MIN({columnReference})" : "NULL")} AS min_value,
                {(metricSupport.SupportsAverage ? $"AVG(({columnReference})::numeric)" : "NULL")} AS average_value,
                {(metricSupport.SupportsMinMax ? $"MAX({columnReference})" : "NULL")} AS max_value,
                {(metricSupport.SupportsStandardDeviation ? $"STDDEV_POP(({columnReference})::double precision)" : "NULL")} AS standard_deviation,
                {(metricSupport.SupportsCharacterLength ? $"MIN(LENGTH(({columnReference})::text))::int" : "NULL::int")} AS min_length,
                {(metricSupport.SupportsCharacterLength ? $"MAX(LENGTH(({columnReference})::text))::int" : "NULL::int")} AS max_length,
                {(metricSupport.SupportsCharacterLength ? $"AVG(LENGTH(({columnReference})::text)::numeric)" : "NULL::numeric")} AS average_length,
                {(metricSupport.SupportsCharacterLength ? $"COALESCE(SUM(CASE WHEN ({columnReference})::text = '' THEN 1 ELSE 0 END), 0)::bigint" : "NULL::bigint")} AS empty_string_count,
                {(metricSupport.SupportsCharacterLength ? $"COALESCE(SUM(CASE WHEN ({columnReference})::text <> '' AND BTRIM(({columnReference})::text) = '' THEN 1 ELSE 0 END), 0)::bigint" : "NULL::bigint")} AS whitespace_only_count,
                {(metricSupport.SupportsFrequency
                    ? $"""
                (
                    SELECT top_value.value_text
                    FROM (
                        SELECT {columnReference}::text AS value_text, COUNT(*)::bigint AS value_count
                        FROM {tableReference}
                        WHERE {columnReference} IS NOT NULL
                        GROUP BY {columnReference}
                        ORDER BY value_count DESC, value_text
                        LIMIT 1
                    ) top_value
                )
                """
                    : "NULL") } AS most_frequent_value,
                {(metricSupport.SupportsFrequency
                    ? $"""
                (
                    SELECT top_count.value_count
                    FROM (
                        SELECT COUNT(*)::bigint AS value_count, {columnReference}::text AS value_text
                        FROM {tableReference}
                        WHERE {columnReference} IS NOT NULL
                        GROUP BY {columnReference}
                        ORDER BY value_count DESC, value_text
                        LIMIT 1
                    ) top_count
                )
                """
                    : "NULL::bigint") } AS most_frequent_count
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
                ProfileNote = metricSupport.ProfileNote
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
            CountDistinct = metricSupport.SupportsDistinct ? distinctCount.ToString(CultureInfo.InvariantCulture) : string.Empty,
            DistinctPercent = metricSupport.SupportsDistinct && totalRows != 0 ? $"{(distinctCount * 100m / totalRows):0.0}%" : string.Empty,
            MinValue = metricSupport.SupportsMinMax ? FormatValue(minRawValue) : string.Empty,
            MaxValue = metricSupport.SupportsMinMax ? FormatValue(maxRawValue) : string.Empty,
            AverageValue = metricSupport.SupportsAverage ? FormatValue(ReadValue(reader, "average_value")) : string.Empty,
            StandardDeviation = metricSupport.SupportsStandardDeviation ? FormatValue(ReadValue(reader, "standard_deviation")) : string.Empty,
            MostFrequentValue = metricSupport.SupportsFrequency ? FormatValue(ReadValue(reader, "most_frequent_value")) : string.Empty,
            MostFrequentCount = metricSupport.SupportsFrequency && mostFrequentCount > 0 ? mostFrequentCount.ToString(CultureInfo.InvariantCulture) : string.Empty,
            MostFrequentPercent = metricSupport.SupportsFrequency && totalRows != 0 && mostFrequentCount != 0 ? $"{(mostFrequentCount * 100m / totalRows):0.0}%" : string.Empty,
            MinLength = metricSupport.SupportsCharacterLength ? ReadNullableInt(reader, "min_length") : null,
            MaxLengthObserved = metricSupport.SupportsCharacterLength ? ReadNullableInt(reader, "max_length") : null,
            AverageLength = metricSupport.SupportsCharacterLength ? ReadNullableDecimal(reader, "average_length") : null,
            EmptyStringCount = metricSupport.SupportsCharacterLength ? ReadNullableLong(reader, "empty_string_count") : null,
            WhitespaceOnlyCount = metricSupport.SupportsCharacterLength ? ReadNullableLong(reader, "whitespace_only_count") : null,
            MinDateValue = IsTemporalType(column.DataType) ? minRawValue as DateTime? : null,
            MaxDateValue = IsTemporalType(column.DataType) ? maxRawValue as DateTime? : null,
            DateRangeDays = IsTemporalType(column.DataType)
                ? GetDateRangeDays(minRawValue, maxRawValue)
                : null,
            ProfileNote = metricSupport.ProfileNote
        };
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

    private static ColumnProfileModel CreateFailedColumnProfile(SchemaColumnModel column, NpgsqlException ex)
    {
        return new ColumnProfileModel
        {
            Ordinal = column.Ordinal,
            Name = column.Name,
            DataType = column.DataType,
            ProfileNote = $"Profiling skipped for this column: {ex.Message}"
        };
    }

    private static async Task<PostgreSqlMetricSupport> ResolveMetricSupportAsync(
        NpgsqlConnection sqlConnection,
        SchemaColumnModel column,
        CancellationToken cancellationToken)
    {
        var normalizedDataType = column.DataType.Trim().ToLowerInvariant();

        bool? catalogSupportsEquality = null;
        bool? catalogSupportsOrdering = null;
        bool? catalogIsNumeric = null;
        bool? catalogIsCharacter = null;

        if (!string.IsNullOrWhiteSpace(column.UdtSchemaName) && !string.IsNullOrWhiteSpace(column.UdtName))
        {
            await using var metadataCommand = sqlConnection.CreateCommand();
            metadataCommand.CommandText = """
                WITH selected_type AS (
                    SELECT CASE
                               WHEN t.typtype = 'd' AND t.typbasetype <> 0 THEN t.typbasetype
                               ELSE t.oid
                           END AS effective_type_oid
                    FROM pg_type t
                    INNER JOIN pg_namespace ns ON ns.oid = t.typnamespace
                    WHERE ns.nspname = @UdtSchemaName
                      AND t.typname = @UdtName
                )
                SELECT
                    EXISTS (
                        SELECT 1
                        FROM pg_operator op
                        WHERE op.oprname = '='
                          AND op.oprleft = st.effective_type_oid
                          AND op.oprright = st.effective_type_oid
                    ) AS supports_equality,
                    EXISTS (
                        SELECT 1
                        FROM pg_opclass opc
                        INNER JOIN pg_am am ON am.oid = opc.opcmethod
                        WHERE am.amname = 'btree'
                          AND opc.opcintype = st.effective_type_oid
                    ) AS supports_ordering,
                    EXISTS (
                        SELECT 1
                        FROM pg_type typ
                        WHERE typ.oid = st.effective_type_oid
                          AND typ.typcategory = 'N'
                    ) AS is_numeric,
                    EXISTS (
                        SELECT 1
                        FROM pg_type typ
                        WHERE typ.oid = st.effective_type_oid
                          AND typ.typcategory = 'S'
                    ) AS is_character
                FROM selected_type st;
                """;
            metadataCommand.Parameters.AddWithValue("@UdtSchemaName", column.UdtSchemaName);
            metadataCommand.Parameters.AddWithValue("@UdtName", column.UdtName);

            await using var metadataReader = await metadataCommand.ExecuteReaderAsync(cancellationToken);
            if (await metadataReader.ReadAsync(cancellationToken))
            {
                catalogSupportsEquality = !metadataReader.IsDBNull(0) && metadataReader.GetBoolean(0);
                catalogSupportsOrdering = !metadataReader.IsDBNull(1) && metadataReader.GetBoolean(1);
                catalogIsNumeric = !metadataReader.IsDBNull(2) && metadataReader.GetBoolean(2);
                catalogIsCharacter = !metadataReader.IsDBNull(3) && metadataReader.GetBoolean(3);
            }
        }

        var supportsEquality = (catalogSupportsEquality == true) || IsLikelyEquatableType(normalizedDataType);
        var supportsOrdering = (catalogSupportsOrdering == true) || IsLikelyOrderableType(normalizedDataType);
        var isNumeric = (catalogIsNumeric == true) || IsKnownNumericType(normalizedDataType);
        var isCharacter = (catalogIsCharacter == true)
            || IsKnownCharacterType(normalizedDataType, column.UdtName)
            || column.MaxLength.HasValue;

        var supportsMinMax = supportsOrdering && normalizedDataType != "boolean";
        var supportsAverage = isNumeric;
        var supportsStandardDeviation = isNumeric;
        var supportsDistinct = supportsEquality;
        var supportsFrequency = supportsEquality;
        var supportsCharacterLength = isCharacter;

        var unsupportedMetrics = new List<string>();
        if (!supportsDistinct)
        {
            unsupportedMetrics.Add("distinct values");
        }

        if (!supportsFrequency)
        {
            unsupportedMetrics.Add("most frequent value");
        }

        if (!supportsMinMax)
        {
            unsupportedMetrics.Add("min/max");
        }

        if (!supportsAverage)
        {
            unsupportedMetrics.Add("average/stddev");
        }

        var profileNote = unsupportedMetrics.Count == 0
            ? null
            : $"Type-aware profiling skipped unsupported metrics: {string.Join(", ", unsupportedMetrics)}.";

        return new PostgreSqlMetricSupport(
            supportsDistinct,
            supportsFrequency,
            supportsMinMax,
            supportsAverage,
            supportsStandardDeviation,
            supportsCharacterLength,
            profileNote);
    }

    private static bool IsKnownNumericType(string normalizedDataType)
    {
        return normalizedDataType is "smallint" or "integer" or "bigint" or "numeric" or "decimal" or "real" or "double precision";
    }

    private static bool IsKnownCharacterType(string normalizedDataType, string? udtName)
    {
        var normalizedUdtName = udtName?.Trim().ToLowerInvariant();
        return normalizedDataType is "text" or "character varying" or "character" or "name"
            || normalizedUdtName is "varchar" or "bpchar" or "text" or "name" or "citext";
    }

    private static bool IsLikelyEquatableType(string normalizedDataType)
    {
        return normalizedDataType is not "json";
    }

    private static bool IsLikelyOrderableType(string normalizedDataType)
    {
        return normalizedDataType is not "json" and not "jsonb";
    }

    private static bool IsTemporalType(string dataType)
    {
        var normalized = dataType.Trim().ToLowerInvariant();
        return normalized is "date" or "timestamp without time zone" or "timestamp with time zone";
    }

    private static int? GetDateRangeDays(object? minValue, object? maxValue)
    {
        return (minValue, maxValue) switch
        {
            (DateTime minDate, DateTime maxDate) => (int)(maxDate.Date - minDate.Date).TotalDays,
            (DateTimeOffset minDate, DateTimeOffset maxDate) => (int)(maxDate.Date - minDate.Date).TotalDays,
            _ => null
        };
    }

    private readonly record struct PostgreSqlMetricSupport(
        bool SupportsDistinct,
        bool SupportsFrequency,
        bool SupportsMinMax,
        bool SupportsAverage,
        bool SupportsStandardDeviation,
        bool SupportsCharacterLength,
        string? ProfileNote);

    private static long ReadLong(NpgsqlDataReader reader, string columnName)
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
            decimal decimalValue => (long)decimalValue,
            _ => Convert.ToInt64(value, CultureInfo.InvariantCulture)
        };
    }

    private static object? ReadValue(NpgsqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal);
    }

    private static int? ReadNullableInt(NpgsqlDataReader reader, string columnName)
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
            _ => Convert.ToInt32(value, CultureInfo.InvariantCulture)
        };
    }

    private static long? ReadNullableLong(NpgsqlDataReader reader, string columnName)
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
            decimal decimalValue => (long)decimalValue,
            _ => Convert.ToInt64(value, CultureInfo.InvariantCulture)
        };
    }

    private static decimal? ReadNullableDecimal(NpgsqlDataReader reader, string columnName)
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
            double doubleValue => (decimal)doubleValue,
            float floatValue => (decimal)floatValue,
            int intValue => intValue,
            long longValue => longValue,
            _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture)
        };
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            TimeSpan timeSpan => timeSpan.ToString(),
            decimal decimalValue => decimalValue.ToString(CultureInfo.InvariantCulture),
            double doubleValue => doubleValue.ToString(CultureInfo.InvariantCulture),
            float floatValue => floatValue.ToString(CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string QuoteIdentifier(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"")}\"";
    }
}
