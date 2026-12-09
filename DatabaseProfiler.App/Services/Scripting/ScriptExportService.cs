using System.IO.Compression;
using System.Text;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Models.Reporting;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Reporting;

namespace DatabaseProfiler.App.Services.Scripting;

public sealed class ScriptExportService
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly SchemaDiscoveryService _schemaDiscoveryService;

    public ScriptExportService(SchemaDiscoveryService schemaDiscoveryService)
    {
        _schemaDiscoveryService = schemaDiscoveryService;
    }

    public async Task<ScriptExportResult> GenerateZipAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyCollection<string> selectedObjectValues,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(selectedObjectValues);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before script export can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before script export can run.");
        }

        var selections = ParseSelectedObjectValues(selectedObjectValues)
            .GroupBy(item => $"{item.Kind}|{item.SchemaName}|{item.ObjectName}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        if (selections.Length == 0)
        {
            throw new InvalidOperationException("Select at least one object before generating a script export.");
        }

        var browser = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);

        if (connection.ProviderType == DatabaseProviderType.MicrosoftAccess)
        {
            var queryNames = selections
                .Where(selection => selection.Kind is "Query" or "View")
                .Select(selection => selection.ObjectName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (queryNames.Length > 0)
            {
                MicrosoftAccessDaoCatalog.GetQuerySqls(connection.ServerName, queryNames, cancellationToken);
            }

            var accessObjects = new List<(string, string)>();
            foreach (var selection in selections)
            {
                var objectType = selection.Kind switch
                {
                    "Form" => "Form",
                    "Report" => "Report",
                    "Macro" => "Macro",
                    "Module" => "Module",
                    _ => null
                };

                if (objectType is not null)
                {
                    accessObjects.Add((objectType, selection.ObjectName));
                }
            }

            if (accessObjects.Count > 0)
            {
                MicrosoftAccessDaoCatalog.GetDefinitionTexts(connection.ServerName, accessObjects, cancellationToken);
            }
        }

        var exportItems = new List<ScriptExportItem>(selections.Length);

        foreach (var selection in selections.OrderBy(item => item.KindOrder).ThenBy(item => item.SchemaName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ObjectName, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            exportItems.Add(await CreateExportItemAsync(connection, databaseName, browser, selection, cancellationToken));
        }

        if (exportItems.Count == 0)
        {
            throw new InvalidOperationException("No scriptable objects were found for the selected items.");
        }

        var bytes = CreateZipArchive(connection.ProviderType, connection.ServerName, databaseName, exportItems);
        ExportArtifactValidator.ValidateZip(bytes);
        var safeDatabaseName = SanitizePathSegment(databaseName);
        var fileName = connection.ProviderType == DatabaseProviderType.MicrosoftAccess
            ? $"{safeDatabaseName}_ScriptExport_{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip"
            : $"DatabaseProfiler_ScriptExport_{DateTime.UtcNow:yyyyMMdd_HHmmss}.zip";
        ExportArtifactValidator.Validate(bytes, "application/zip", fileName, "application/zip");
        return new ScriptExportResult(bytes, "application/zip", fileName);
    }

    private async Task<ScriptExportItem> CreateExportItemAsync(
        ConnectionSessionModel connection,
        string databaseName,
        SchemaBrowserViewModel browser,
        ScriptExportSelection selection,
        CancellationToken cancellationToken)
    {
        return selection.Kind switch
        {
            "Table" => await CreateTableExportItemAsync(connection, databaseName, browser.Tables, selection, cancellationToken),
            "View" => await CreateScriptExportItemAsync(connection, databaseName, browser.Views, selection, "Views", cancellationToken),
            "StoredProcedure" => await CreateScriptExportItemAsync(connection, databaseName, browser.StoredProcedures, selection, "Stored Procedures", cancellationToken),
            "Function" => await CreateScriptExportItemAsync(connection, databaseName, browser.Functions, selection, "Functions", cancellationToken),
            "UserDefinedType" => await CreateUserDefinedTypeExportItemAsync(connection, databaseName, browser.UserDefinedTypes, selection, cancellationToken),
            "Query" => await CreateScriptExportItemAsync(connection, databaseName, browser.Views, selection, "Queries", cancellationToken),
            "Macro" => await CreateScriptExportItemAsync(connection, databaseName, browser.Functions, selection, "Macros", cancellationToken),
            "Module" => await CreateScriptExportItemAsync(connection, databaseName, browser.StoredProcedures, selection, "Modules", cancellationToken),
            "Form" => await CreateScriptExportItemAsync(connection, databaseName, browser.AccessForms, selection, "Forms", cancellationToken),
            "Report" => await CreateScriptExportItemAsync(connection, databaseName, browser.AccessReports, selection, "Reports", cancellationToken),
            _ => throw new InvalidOperationException($"Unsupported object kind '{selection.Kind}'.")
        };
    }

    private async Task<ScriptExportItem> CreateScriptExportItemAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<SchemaObjectEntryModel> items,
        ScriptExportSelection selection,
        string folderName,
        CancellationToken cancellationToken)
    {
        var item = items.FirstOrDefault(candidate =>
            string.Equals(candidate.SchemaName, selection.SchemaName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.Name, selection.ObjectName, StringComparison.OrdinalIgnoreCase));

        if (item is null)
        {
            throw new InvalidOperationException($"The selected object '{selection.DisplayName}' could not be resolved.");
        }

        var script = await _schemaDiscoveryService.DiscoverObjectScriptAsync(
            connection,
            databaseName,
            selection.Kind,
            selection.SchemaName,
            selection.ObjectName,
            cancellationToken);

        var extension = DetermineScriptFileExtension(connection.ProviderType, selection.Kind);
        return new ScriptExportItem(
            selection.Kind,
            folderName,
            selection.SchemaName,
            selection.ObjectName,
            script,
            CreateScriptFilePath(folderName, selection.SchemaName, selection.ObjectName, extension),
            selection.KindOrder,
            string.Equals(extension, "sql", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<ScriptExportItem> CreateUserDefinedTypeExportItemAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<UserDefinedTypeModel> items,
        ScriptExportSelection selection,
        CancellationToken cancellationToken)
    {
        var item = items.FirstOrDefault(candidate =>
            string.Equals(candidate.SchemaName, selection.SchemaName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.Name, selection.ObjectName, StringComparison.OrdinalIgnoreCase));

        if (item is null)
        {
            throw new InvalidOperationException($"The selected object '{selection.DisplayName}' could not be resolved.");
        }

        var script = await _schemaDiscoveryService.DiscoverObjectScriptAsync(
            connection,
            databaseName,
            selection.Kind,
            selection.SchemaName,
            selection.ObjectName,
            cancellationToken);

        var extension = DetermineScriptFileExtension(connection.ProviderType, selection.Kind);
        return new ScriptExportItem(
            selection.Kind,
            "User-Defined Types",
            selection.SchemaName,
            selection.ObjectName,
            script,
            CreateScriptFilePath("User-Defined Types", selection.SchemaName, selection.ObjectName, extension),
            selection.KindOrder,
            string.Equals(extension, "sql", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<ScriptExportItem> CreateTableExportItemAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<SchemaTableModel> tables,
        ScriptExportSelection selection,
        CancellationToken cancellationToken)
    {
        var table = tables.FirstOrDefault(candidate =>
            string.Equals(candidate.SchemaName, selection.SchemaName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.Name, selection.ObjectName, StringComparison.OrdinalIgnoreCase));

        if (table is null)
        {
            throw new InvalidOperationException($"The selected object '{selection.DisplayName}' could not be resolved.");
        }

        var browser = await _schemaDiscoveryService.DiscoverColumnBrowserAsync(
            connection,
            databaseName,
            tables,
            selection.SchemaName,
            selection.ObjectName,
            cancellationToken);

        var script = BuildCreateTableScript(connection.ProviderType, table, browser.Columns);
        var extension = DetermineScriptFileExtension(connection.ProviderType, selection.Kind);
        return new ScriptExportItem(
            selection.Kind,
            "Tables",
            selection.SchemaName,
            selection.ObjectName,
            script,
            CreateScriptFilePath("Tables", selection.SchemaName, selection.ObjectName, extension),
            selection.KindOrder,
            string.Equals(extension, "sql", StringComparison.OrdinalIgnoreCase));
    }

    private static byte[] CreateZipArchive(DatabaseProviderType providerType, string serverName, string databaseName, IReadOnlyList<ScriptExportItem> exportItems)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestText = BuildManifestText(serverName, databaseName, exportItems);
            WriteTextEntry(archive, "MANIFEST.txt", manifestText);

            var sqlItems = exportItems.Where(item => item.IsSqlScript).ToArray();
            if (sqlItems.Length > 0)
            {
                var combinedSqlText = BuildCombinedScriptText(providerType, serverName, databaseName, sqlItems);
                WriteTextEntry(archive, "COMBINED.sql", combinedSqlText);
            }

            var nonSqlItems = exportItems.Where(item => !item.IsSqlScript).ToArray();
            if (nonSqlItems.Length > 0)
            {
                var combinedText = BuildCombinedScriptText(providerType, serverName, databaseName, nonSqlItems);
                WriteTextEntry(archive, "COMBINED.txt", combinedText);
            }

            foreach (var item in exportItems)
            {
                WriteTextEntry(archive, item.FilePath, BuildSingleScriptText(item));
            }
        }

        return stream.ToArray();
    }

    private static string BuildManifestText(string serverName, string databaseName, IReadOnlyList<ScriptExportItem> exportItems)
    {
        var builder = new StringBuilder();
        builder.AppendLine("DatabaseProfiler Script Export Package");
        builder.AppendLine($"Generated: {DateTimeOffset.UtcNow:O}");
        builder.AppendLine($"Server: {serverName}");
        builder.AppendLine($"Database: {databaseName}");
        builder.AppendLine($"Object count: {exportItems.Count}");
        builder.AppendLine();

        foreach (var group in exportItems.GroupBy(item => item.KindLabel).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            builder.AppendLine($"[{group.Key}] {group.Count()} file(s)");
            foreach (var item in group)
            {
                builder.AppendLine($"- {item.FilePath}");
            }

            builder.AppendLine();
        }

        var hasSql = exportItems.Any(item => item.IsSqlScript);
        var hasNonSql = exportItems.Any(item => !item.IsSqlScript);

        if (hasSql)
        {
            builder.AppendLine("Use COMBINED.sql to run SQL scripts in sequence where supported.");
        }

        if (hasNonSql)
        {
            builder.AppendLine("Use COMBINED.txt to review non-SQL object text exports.");
        }

        return builder.ToString();
    }

    private static string BuildCombinedScriptText(DatabaseProviderType providerType, string serverName, string databaseName, IReadOnlyList<ScriptExportItem> exportItems)
    {
        var builder = new StringBuilder();
        builder.AppendLine("-- DatabaseProfiler Script Export");
        builder.AppendLine($"-- Server: {serverName}");
        builder.AppendLine($"-- Database: {databaseName}");
        builder.AppendLine($"-- Generated: {DateTimeOffset.UtcNow:O}");
        builder.AppendLine();

        foreach (var item in exportItems)
        {
            builder.AppendLine(BuildSectionHeader(item));
            builder.AppendLine(NormalizeLineEndings(string.IsNullOrWhiteSpace(item.ScriptText)
                ? "-- No CREATE script was returned for this object."
                : item.ScriptText).TrimEnd());
            builder.AppendLine();
            if (providerType == DatabaseProviderType.SqlServer)
            {
                builder.AppendLine("GO");
            }
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string BuildSingleScriptText(ScriptExportItem item)
    {
        var builder = new StringBuilder();
        builder.AppendLine(BuildSectionHeader(item));
        builder.AppendLine(NormalizeLineEndings(string.IsNullOrWhiteSpace(item.ScriptText)
            ? "-- No CREATE script was returned for this object."
            : item.ScriptText).TrimEnd());
        return builder.ToString();
    }

    private static string BuildSectionHeader(ScriptExportItem item)
    {
        return $"-- ================================================================================\r\n-- {item.KindLabel}: {item.DisplayName}\r\n-- File: {item.FilePath}\r\n-- ================================================================================";
    }

    private static void WriteTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, Utf8NoBom, 1024, leaveOpen: false);
        writer.Write(content);
    }

    private static string BuildCreateTableScript(DatabaseProviderType providerType, SchemaTableModel table, IReadOnlyList<SchemaColumnModel> columns)
    {
        var builder = new StringBuilder();
        builder.AppendLine("-- DatabaseProfiler Script Export");
        builder.AppendLine($"-- Table: {table.DisplayName}");
        builder.AppendLine($"-- Rows: {table.RowCount:N0} | Columns: {table.ColumnCount}");
        builder.AppendLine();
        builder.AppendLine($"CREATE TABLE {QuoteQualifiedIdentifier(providerType, table.SchemaName, table.Name)} (");

        var primaryKeyColumns = columns.Where(column => column.IsPrimaryKey).ToArray();
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var isLastColumn = i == columns.Count - 1 && primaryKeyColumns.Length == 0;
            builder.Append("    ");
            builder.Append(QuoteIdentifier(providerType, column.Name));
            builder.Append(' ');

            if (column.IsComputed && !string.IsNullOrWhiteSpace(column.ComputedDefinition))
            {
                builder.Append("AS ");
                builder.Append(column.ComputedDefinition);
            }
            else
            {
                builder.Append(column.DataType);

                if (!string.IsNullOrWhiteSpace(column.ColumnCollation))
                {
                    builder.Append(" COLLATE ");
                    builder.Append(column.ColumnCollation);
                }

                if (column.IsIdentity)
                {
                    builder.Append(FormatIdentity(providerType, column));
                }

                builder.Append(column.IsNullable ? " NULL" : " NOT NULL");

                if (!string.IsNullOrWhiteSpace(column.DefaultValue))
                {
                    builder.Append(" DEFAULT ");
                    builder.Append(column.DefaultValue);
                }
            }

            if (!isLastColumn)
            {
                builder.Append(',');
            }

            builder.AppendLine();
        }

        if (primaryKeyColumns.Length > 0)
        {
            var pkColumns = string.Join(", ", primaryKeyColumns.Select(column => QuoteIdentifier(providerType, column.Name)));
            builder.AppendLine($"    CONSTRAINT {QuoteIdentifier(providerType, $"PK_{table.Name}")} PRIMARY KEY ({pkColumns})");
        }

        builder.AppendLine(");");
        return builder.ToString();
    }

    private static string QuoteQualifiedIdentifier(DatabaseProviderType providerType, string schemaName, string objectName)
    {
        return $"{QuoteIdentifier(providerType, schemaName)}.{QuoteIdentifier(providerType, objectName)}";
    }

    private static string QuoteIdentifier(DatabaseProviderType providerType, string value)
    {
        return providerType switch
        {
            DatabaseProviderType.PostgreSql => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.IBMDb2 => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.Oracle => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.MySql => $"`{value.Replace("`", "``", StringComparison.Ordinal)}`",
            _ => $"[{value.Replace("]", "]]", StringComparison.Ordinal)}]"
        };
    }

    private static string FormatIdentity(DatabaseProviderType providerType, SchemaColumnModel column)
    {
        return providerType switch
        {
            DatabaseProviderType.PostgreSql => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.IBMDb2 => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.Oracle => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.MySql => " AUTO_INCREMENT",
            _ => $" IDENTITY({column.IdentitySeed ?? 1},{column.IdentityIncrement ?? 1})"
        };
    }

    private static string CreateScriptFilePath(string folderName, string schemaName, string objectName, string extension)
    {
        var safeFolderName = SanitizePathSegment(folderName);
        var safeObjectName = SanitizePathSegment(objectName);
        var safeExtension = SanitizePathSegment(extension);
        var schemaPrefix = string.IsNullOrWhiteSpace(schemaName)
            ? string.Empty
            : $"{SanitizePathSegment(schemaName)}.";

        return $"{safeFolderName}/{schemaPrefix}{safeObjectName}.{safeExtension}";
    }

    private static string DetermineScriptFileExtension(DatabaseProviderType providerType, string kind)
    {
        if (providerType == DatabaseProviderType.MicrosoftAccess && !IsSqlScriptKind(kind))
        {
            return "txt";
        }

        return "sql";
    }

    private static bool IsSqlScriptKind(string kind)
    {
        return kind switch
        {
            "Table" => true,
            "View" => true,
            "StoredProcedure" => true,
            "Function" => true,
            "UserDefinedType" => true,
            "Query" => true,
            "Macro" => false,
            "Module" => false,
            "Form" => false,
            "Report" => false,
            _ => true
        };
    }

    private static string SanitizePathSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Unknown";
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(invalidChars.Contains(character) ? '_' : character);
        }

        return builder.ToString();
    }

    private static string NormalizeLineEndings(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    private static IEnumerable<ScriptExportSelection> ParseSelectedObjectValues(IReadOnlyCollection<string> selectedObjectValues)
    {
        foreach (var value in selectedObjectValues)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var parts = value.Split('|', 3, StringSplitOptions.TrimEntries);
            if (parts.Length == 2)
            {
                if (parts[0].Equals("Table", StringComparison.OrdinalIgnoreCase))
                {
                    yield return new ScriptExportSelection("Table", string.Empty, parts[1], 10);
                }
                else
                {
                    yield return new ScriptExportSelection("Table", parts[0], parts[1], 10);
                }
                continue;
            }

            if (parts.Length != 3)
            {
                throw new InvalidOperationException($"Invalid script selection '{value}'.");
            }

            var kind = parts[0];
            var kindOrder = kind switch
            {
                "Table" => 10,
                "View" => 20,
                "StoredProcedure" => 30,
                "Function" => 40,
                "UserDefinedType" => 50,
                "Query" => 60,
                "Macro" => 70,
                "Module" => 80,
                "Form" => 90,
                "Report" => 100,
                _ => throw new InvalidOperationException($"Unsupported object kind '{kind}'.")
            };

            yield return new ScriptExportSelection(kind, parts[1], parts[2], kindOrder);
        }
    }

    private sealed record ScriptExportSelection(string Kind, string SchemaName, string ObjectName, int KindOrder)
    {
        public string DisplayName => string.IsNullOrWhiteSpace(SchemaName) ? ObjectName : $"{SchemaName}.{ObjectName}";
    }

    private sealed record ScriptExportItem(
        string KindLabel,
        string FolderName,
        string SchemaName,
        string ObjectName,
        string? ScriptText,
        string FilePath,
        int KindOrder,
        bool IsSqlScript)
    {
        public string DisplayName => string.IsNullOrWhiteSpace(SchemaName) ? ObjectName : $"{SchemaName}.{ObjectName}";
    }
}
