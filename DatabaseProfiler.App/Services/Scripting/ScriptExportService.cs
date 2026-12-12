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
        ScriptDialectOption scriptDialect,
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
            .GroupBy(item => $"{item.Kind}|{item.SchemaName}|{item.ParentName}|{item.ObjectName}|{item.Scope}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        if (selections.Length == 0)
        {
            throw new InvalidOperationException("Select at least one object before generating a script export.");
        }

        var browser = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
        var renderingDialect = ResolveRenderingDialect(connection.ProviderType, scriptDialect);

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
            exportItems.Add(await CreateExportItemAsync(connection, databaseName, browser, selection, scriptDialect, renderingDialect, cancellationToken));
        }

        if (exportItems.Count == 0)
        {
            throw new InvalidOperationException("No scriptable objects were found for the selected items.");
        }

        var bytes = CreateZipArchive(renderingDialect, connection.ServerName, databaseName, exportItems);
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
        ScriptDialectOption scriptDialect,
        ScriptRenderingDialect renderingDialect,
        CancellationToken cancellationToken)
    {
        return selection.Kind switch
        {
            "Table" => await CreateTableExportItemAsync(connection, databaseName, browser.Tables, selection, renderingDialect, cancellationToken),
            "View" => await CreateScriptExportItemAsync(connection, databaseName, browser.Views, selection, "Views", scriptDialect, cancellationToken),
            "StoredProcedure" => await CreateScriptExportItemAsync(connection, databaseName, browser.StoredProcedures, selection, "Stored Procedures", scriptDialect, cancellationToken),
            "Function" => await CreateScriptExportItemAsync(connection, databaseName, browser.Functions, selection, "Functions", scriptDialect, cancellationToken),
            "UserDefinedType" => await CreateUserDefinedTypeExportItemAsync(connection, databaseName, browser.UserDefinedTypes, selection, scriptDialect, cancellationToken),
            "Trigger" => await CreateTriggerExportItemAsync(connection, databaseName, browser, selection, scriptDialect, cancellationToken),
            "Query" => await CreateScriptExportItemAsync(connection, databaseName, browser.Views, selection, "Queries", scriptDialect, cancellationToken),
            "Macro" => await CreateScriptExportItemAsync(connection, databaseName, browser.Functions, selection, "Macros", scriptDialect, cancellationToken),
            "Module" => await CreateScriptExportItemAsync(connection, databaseName, browser.StoredProcedures, selection, "Modules", scriptDialect, cancellationToken),
            "Form" => await CreateScriptExportItemAsync(connection, databaseName, browser.AccessForms, selection, "Forms", scriptDialect, cancellationToken),
            "Report" => await CreateScriptExportItemAsync(connection, databaseName, browser.AccessReports, selection, "Reports", scriptDialect, cancellationToken),
            _ => throw new InvalidOperationException($"Unsupported object kind '{selection.Kind}'.")
        };
    }

    private async Task<ScriptExportItem> CreateScriptExportItemAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<SchemaObjectEntryModel> items,
        ScriptExportSelection selection,
        string folderName,
        ScriptDialectOption scriptDialect,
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
            scriptDialect,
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
        ScriptDialectOption scriptDialect,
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
            scriptDialect,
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
        ScriptRenderingDialect renderingDialect,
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

        var script = BuildCreateTableScript(renderingDialect, table, browser.Columns);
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

    private async Task<ScriptExportItem> CreateTriggerExportItemAsync(
        ConnectionSessionModel connection,
        string databaseName,
        SchemaBrowserViewModel browser,
        ScriptExportSelection selection,
        ScriptDialectOption scriptDialect,
        CancellationToken cancellationToken)
    {
        var triggers = browser.ObjectLevelTriggers
            .Concat(browser.DatabaseLevelTriggers)
            .Concat(browser.ServerLevelTriggers)
            .ToArray();

        var trigger = triggers.FirstOrDefault(candidate =>
            string.Equals(candidate.SchemaName ?? string.Empty, selection.SchemaName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.TableName ?? string.Empty, selection.ParentName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.Name, selection.ObjectName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.TriggerScope, selection.Scope ?? candidate.TriggerScope, StringComparison.OrdinalIgnoreCase));

        if (trigger is null)
        {
            throw new InvalidOperationException($"The selected object '{selection.DisplayName}' could not be resolved.");
        }

        var script = await _schemaDiscoveryService.DiscoverObjectScriptAsync(
            connection,
            databaseName,
            selection.Kind,
            selection.SchemaName,
            selection.ObjectName,
            scriptDialect,
            cancellationToken);

        var extension = DetermineScriptFileExtension(connection.ProviderType, selection.Kind);
        var fileObjectName = string.IsNullOrWhiteSpace(trigger.TableName)
            ? trigger.Name
            : $"{trigger.TableName}.{trigger.Name}";

        return new ScriptExportItem(
            selection.Kind,
            "Triggers",
            selection.SchemaName,
            fileObjectName,
            script,
            CreateScriptFilePath("Triggers", selection.SchemaName, fileObjectName, extension),
            selection.KindOrder,
            string.Equals(extension, "sql", StringComparison.OrdinalIgnoreCase));
    }

    private static byte[] CreateZipArchive(ScriptRenderingDialect renderingDialect, string serverName, string databaseName, IReadOnlyList<ScriptExportItem> exportItems)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestText = BuildManifestText(renderingDialect, serverName, databaseName, exportItems);
            WriteTextEntry(archive, "MANIFEST.txt", manifestText);
            WriteTextEntry(archive, "MIGRATION-REVIEW.txt", BuildMigrationReviewText(renderingDialect, exportItems));

            var sqlItems = exportItems.Where(item => item.IsSqlScript).ToArray();
            if (sqlItems.Length > 0)
            {
                var combinedSqlText = BuildCombinedScriptText(renderingDialect, serverName, databaseName, sqlItems);
                WriteTextEntry(archive, "COMBINED.sql", combinedSqlText);
            }

            var nonSqlItems = exportItems.Where(item => !item.IsSqlScript).ToArray();
            if (nonSqlItems.Length > 0)
            {
                var combinedText = BuildCombinedScriptText(renderingDialect, serverName, databaseName, nonSqlItems);
                WriteTextEntry(archive, "COMBINED.txt", combinedText);
            }

            foreach (var item in exportItems)
            {
                WriteTextEntry(archive, item.FilePath, BuildSingleScriptText(item));
            }
        }

        return stream.ToArray();
    }

    private static string BuildManifestText(ScriptRenderingDialect renderingDialect, string serverName, string databaseName, IReadOnlyList<ScriptExportItem> exportItems)
    {
        var builder = new StringBuilder();
        builder.AppendLine("DatabaseProfiler Script Export Package");
        builder.AppendLine($"Generated: {DateTimeOffset.UtcNow:O}");
        builder.AppendLine($"Server: {serverName}");
        builder.AppendLine($"Database: {databaseName}");
        builder.AppendLine($"Source provider: {DatabaseProviderCapabilities.GetDisplayName(renderingDialect.SourceProviderType)}");
        builder.AppendLine($"Script target dialect: {renderingDialect.DisplayName}");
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
        builder.AppendLine("Read MIGRATION-REVIEW.txt before executing any cross-provider scripts.");
        builder.AppendLine();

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

    private static string BuildMigrationReviewText(
        ScriptRenderingDialect renderingDialect,
        IReadOnlyList<ScriptExportItem> exportItems)
    {
        var builder = new StringBuilder();
        builder.AppendLine("DatabaseProfiler Migration Review");
        builder.AppendLine($"Source provider: {DatabaseProviderCapabilities.GetDisplayName(renderingDialect.SourceProviderType)}");
        builder.AppendLine($"Script target dialect: {renderingDialect.DisplayName}");
        builder.AppendLine("Review every item below in a non-production migration environment before execution.");
        builder.AppendLine();

        foreach (var item in exportItems)
        {
            builder.AppendLine($"[{item.KindLabel}] {item.DisplayName}");
            var comments = (item.ScriptText ?? string.Empty)
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.TrimStart().StartsWith("--", StringComparison.Ordinal)
                    && (line.Contains("MIGRATION REVIEW", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("PARTIAL TRANSLATION", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("TRANSLATION REQUIRED", StringComparison.OrdinalIgnoreCase)))
                .ToArray();

            if (comments.Length == 0)
            {
                builder.AppendLine(renderingDialect.RequiresTranslation
                    ? "- Review: no automated migration diagnostic was generated; compare source and target output manually."
                    : "- Native output: no cross-provider translation requested.");
            }
            else
            {
                foreach (var comment in comments)
                {
                    builder.AppendLine($"- {comment.TrimStart().TrimStart('-').TrimStart()}");
                }
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string BuildCombinedScriptText(ScriptRenderingDialect renderingDialect, string serverName, string databaseName, IReadOnlyList<ScriptExportItem> exportItems)
    {
        var builder = new StringBuilder();
        builder.AppendLine("-- DatabaseProfiler Script Export");
        builder.AppendLine($"-- Source provider: {DatabaseProviderCapabilities.GetDisplayName(renderingDialect.SourceProviderType)}");
        builder.AppendLine($"-- Script target dialect: {renderingDialect.DisplayName}");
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
            if (renderingDialect.IsSqlServerBatchDialect)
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

    private static string BuildCreateTableScript(ScriptRenderingDialect renderingDialect, SchemaTableModel table, IReadOnlyList<SchemaColumnModel> columns)
    {
        var builder = new StringBuilder();
        builder.AppendLine("-- DatabaseProfiler Script Export");
        builder.AppendLine($"-- Table: {table.DisplayName}");
        builder.AppendLine($"-- Rows: {table.RowCount:N0} | Columns: {table.ColumnCount}");
        builder.AppendLine($"-- Source provider: {DatabaseProviderCapabilities.GetDisplayName(renderingDialect.SourceProviderType)}");
        builder.AppendLine($"-- Script target dialect: {renderingDialect.DisplayName}");
        if (renderingDialect.RequiresTranslation)
        {
            builder.AppendLine("-- Adaptation note: Review computed expressions, default expressions, collations, and provider-specific types before execution.");
        }
        builder.AppendLine();
        builder.AppendLine($"CREATE TABLE {QuoteQualifiedIdentifier(renderingDialect, table.SchemaName, table.Name)} (");

        var primaryKeyColumns = columns.Where(column => column.IsPrimaryKey).ToArray();
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var isLastColumn = i == columns.Count - 1 && primaryKeyColumns.Length == 0;
            builder.Append("    ");
            builder.Append(QuoteIdentifier(renderingDialect, column.Name));
            builder.Append(' ');

            if (column.IsComputed && !string.IsNullOrWhiteSpace(column.ComputedDefinition))
            {
                builder.Append("AS ");
                builder.Append(column.ComputedDefinition);
            }
            else
            {
                builder.Append(RenderDataType(renderingDialect, column));

                if (!renderingDialect.RequiresTranslation && !string.IsNullOrWhiteSpace(column.ColumnCollation))
                {
                    builder.Append(" COLLATE ");
                    builder.Append(column.ColumnCollation);
                }

                if (column.IsIdentity)
                {
                    var identityFragment = FormatIdentity(renderingDialect, column);
                    if (!string.IsNullOrWhiteSpace(identityFragment))
                    {
                        builder.Append(identityFragment);
                    }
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
            var pkColumns = string.Join(", ", primaryKeyColumns.Select(column => QuoteIdentifier(renderingDialect, column.Name)));
            builder.AppendLine($"    CONSTRAINT {QuoteIdentifier(renderingDialect, $"PK_{table.Name}")} PRIMARY KEY ({pkColumns})");
        }

        builder.AppendLine(");");
        return builder.ToString();
    }

    private static string QuoteQualifiedIdentifier(ScriptRenderingDialect renderingDialect, string schemaName, string objectName)
    {
        return string.IsNullOrWhiteSpace(schemaName)
            ? QuoteIdentifier(renderingDialect, objectName)
            : $"{QuoteIdentifier(renderingDialect, schemaName)}.{QuoteIdentifier(renderingDialect, objectName)}";
    }

    private static string QuoteIdentifier(ScriptRenderingDialect renderingDialect, string value)
    {
        if (renderingDialect.UseAnsiSql)
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return renderingDialect.ProviderType switch
        {
            DatabaseProviderType.PostgreSql => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.IBMDb2 => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.Oracle => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.Sqlite => $"\"{value.Replace("\"", "\"\"")}\"",
            DatabaseProviderType.MySql => $"`{value.Replace("`", "``", StringComparison.Ordinal)}`",
            _ => $"[{value.Replace("]", "]]", StringComparison.Ordinal)}]"
        };
    }

    private static string FormatIdentity(ScriptRenderingDialect renderingDialect, SchemaColumnModel column)
    {
        if (renderingDialect.UseAnsiSql)
        {
            return string.Empty;
        }

        return renderingDialect.ProviderType switch
        {
            DatabaseProviderType.PostgreSql => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.IBMDb2 => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.Oracle => $" GENERATED BY DEFAULT AS IDENTITY (START WITH {column.IdentitySeed ?? 1} INCREMENT BY {column.IdentityIncrement ?? 1})",
            DatabaseProviderType.MySql => " AUTO_INCREMENT",
            DatabaseProviderType.SqlServer => $" IDENTITY({column.IdentitySeed ?? 1},{column.IdentityIncrement ?? 1})",
            _ => string.Empty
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

    private static string RenderDataType(ScriptRenderingDialect renderingDialect, SchemaColumnModel column)
    {
        if (!renderingDialect.RequiresTranslation)
        {
            return column.DataType;
        }

        var sourceType = column.DataType.Trim();
        var baseType = sourceType;
        var parameterStart = sourceType.IndexOf('(');
        if (parameterStart >= 0)
        {
            baseType = sourceType[..parameterStart];
        }

        baseType = baseType.Trim().ToLowerInvariant();
        var length = string.IsNullOrWhiteSpace(column.LengthDisplay)
            ? sourceType.Contains('(', StringComparison.Ordinal) ? sourceType[(sourceType.IndexOf('(') + 1)..sourceType.LastIndexOf(')')] : string.Empty
            : column.LengthDisplay;

        var target = renderingDialect.ProviderType;
        if (renderingDialect.UseAnsiSql)
        {
            return RenderAnsiType(baseType, length, sourceType);
        }

        return target switch
        {
            DatabaseProviderType.SqlServer => RenderSqlServerType(baseType, length, sourceType),
            DatabaseProviderType.PostgreSql => RenderPostgreSqlType(baseType, length, sourceType),
            DatabaseProviderType.Oracle => RenderOracleType(baseType, length, sourceType),
            DatabaseProviderType.MySql => RenderMySqlType(baseType, length, sourceType),
            DatabaseProviderType.Sqlite => RenderSqliteType(baseType, length, sourceType),
            DatabaseProviderType.IBMDb2 => RenderDb2Type(baseType, length, sourceType),
            DatabaseProviderType.MicrosoftAccess => RenderAccessType(baseType, length, sourceType),
            _ => sourceType
        };
    }

    private static string RenderAnsiType(string type, string length, string sourceType)
    {
        if (IsUnboundedCharacterType(type, length)) return "CLOB";
        return type switch
        {
        "char" or "nchar" => WithLength("CHAR", length),
        "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength("VARCHAR", length),
        "tinyint" or "smallint" => "SMALLINT",
        "int" or "integer" or "int4" or "mediumint" => "INTEGER",
        "bigint" or "int8" => "BIGINT",
        "decimal" or "numeric" or "number" or "dec" => WithLength("DECIMAL", length),
        "real" or "float4" => "REAL",
        "float" or "float8" or "double" or "double precision" => "DOUBLE PRECISION",
        "bit" or "boolean" or "bool" => "BOOLEAN",
        "date" => "DATE",
        "time" => "TIME",
        "datetime" or "datetime2" or "timestamp" or "timestamp with time zone" or "timestamptz" => "TIMESTAMP",
        "text" or "ntext" or "clob" or "longtext" => "CLOB",
        "binary" or "varbinary" or "bytea" or "blob" or "raw" or "long raw" => "BLOB",
        "uuid" or "uniqueidentifier" => "CHAR(36)",
        _ => sourceType
        };
    }

    private static string RenderSqlServerType(string type, string length, string sourceType) => type switch
    {
        "char" or "nchar" => WithLength(type == "nchar" ? "nchar" : "char", length),
        "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength(type.StartsWith('n') ? "nvarchar" : "varchar", length),
        "tinyint" => "tinyint",
        "smallint" or "int2" => "smallint",
        "int" or "integer" or "int4" or "mediumint" => "int",
        "bigint" or "int8" => "bigint",
        "decimal" or "numeric" or "number" or "dec" => WithLength("decimal", length),
        "real" or "float4" => "real",
        "float" or "float8" or "double" or "double precision" => "float",
        "boolean" or "bool" => "bit",
        "bit" => "bit",
        "date" => "date",
        "time" => "time",
        "datetime" or "timestamp" or "timestamp with time zone" or "timestamptz" => "datetime2",
        "datetime2" => "datetime2",
        "text" or "clob" or "longtext" => "nvarchar(max)",
        "ntext" => "nvarchar(max)",
        "binary" or "varbinary" => WithLength(type == "binary" ? "binary" : "varbinary", length),
        "bytea" or "blob" or "raw" or "long raw" => "varbinary(max)",
        "uuid" => "uniqueidentifier",
        "uniqueidentifier" => "uniqueidentifier",
        _ => sourceType
    };

    private static string RenderPostgreSqlType(string type, string length, string sourceType)
    {
        if (IsUnboundedCharacterType(type, length)) return "text";
        return type switch
        {
        "char" or "nchar" => WithLength("char", length),
        "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength("varchar", length),
        "tinyint" or "smallint" or "int2" => "smallint",
        "int" or "integer" or "int4" or "mediumint" => "integer",
        "bigint" or "int8" => "bigint",
        "decimal" or "numeric" or "number" or "dec" => WithLength("numeric", length),
        "real" or "float4" => "real",
        "float" or "float8" or "double" or "double precision" => "double precision",
        "bit" or "boolean" or "bool" => "boolean",
        "date" => "date",
        "time" => "time",
        "datetime" or "datetime2" or "timestamp" => "timestamp",
        "timestamp with time zone" or "timestamptz" => "timestamptz",
        "text" or "ntext" or "clob" or "longtext" => "text",
        "binary" or "varbinary" or "bytea" or "blob" or "raw" or "long raw" => "bytea",
        "uuid" or "uniqueidentifier" => "uuid",
        _ => sourceType
        };
    }

    private static string RenderOracleType(string type, string length, string sourceType)
    {
        if (IsUnboundedCharacterType(type, length)) return "CLOB";
        return type switch
        {
        "char" or "nchar" => WithLength(type == "nchar" ? "NCHAR" : "CHAR", length),
        "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength(type == "nvarchar" ? "NVARCHAR2" : "VARCHAR2", length),
        "tinyint" or "smallint" or "int2" => "NUMBER(3)",
        "int" or "integer" or "int4" or "mediumint" => "NUMBER(10)",
        "bigint" or "int8" => "NUMBER(19)",
        "decimal" or "numeric" or "number" or "dec" => WithLength("NUMBER", length),
        "real" or "float4" or "float" or "float8" or "double" or "double precision" => "BINARY_DOUBLE",
        "bit" or "boolean" or "bool" => "NUMBER(1)",
        "date" or "datetime" or "datetime2" or "timestamp" => "DATE",
        "timestamp with time zone" or "timestamptz" => "TIMESTAMP WITH TIME ZONE",
        "time" => "TIMESTAMP",
        "text" or "ntext" or "clob" or "longtext" => "CLOB",
        "binary" or "varbinary" or "bytea" or "blob" => "BLOB",
        "raw" or "long raw" => "RAW",
        "uuid" or "uniqueidentifier" => "RAW(16)",
        _ => sourceType
        };
    }

    private static string RenderMySqlType(string type, string length, string sourceType)
    {
        if (IsUnboundedCharacterType(type, length)) return "LONGTEXT";
        return type switch
        {
        "char" or "nchar" => WithLength("CHAR", length),
        "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength("VARCHAR", length),
        "tinyint" => "TINYINT",
        "smallint" or "int2" => "SMALLINT",
        "int" or "integer" or "int4" or "mediumint" => "INT",
        "bigint" or "int8" => "BIGINT",
        "decimal" or "numeric" or "number" or "dec" => WithLength("DECIMAL", length),
        "real" or "float4" => "FLOAT",
        "float" or "float8" or "double" or "double precision" => "DOUBLE",
        "bit" or "boolean" or "bool" => "BOOLEAN",
        "date" => "DATE",
        "time" => "TIME",
        "datetime" or "datetime2" or "timestamp" => "DATETIME",
        "timestamp with time zone" or "timestamptz" => "TIMESTAMP",
        "text" or "ntext" or "clob" => "LONGTEXT",
        "longtext" => "LONGTEXT",
        "binary" or "varbinary" => WithLength(type == "binary" ? "BINARY" : "VARBINARY", length),
        "bytea" or "blob" or "raw" or "long raw" => "LONGBLOB",
        "uuid" or "uniqueidentifier" => "CHAR(36)",
        _ => sourceType
        };
    }

    private static string RenderSqliteType(string type, string length, string sourceType) => type switch
    {
        "tinyint" or "smallint" or "int2" or "int" or "integer" or "int4" or "mediumint" or "bigint" or "int8" or "bit" or "boolean" or "bool" or "date" or "time" or "datetime" or "datetime2" or "timestamp" or "timestamp with time zone" or "timestamptz" => "INTEGER",
        "decimal" or "numeric" or "number" or "dec" or "real" or "float4" or "float" or "float8" or "double" or "double precision" => "REAL",
        "binary" or "varbinary" or "bytea" or "blob" or "raw" or "long raw" => "BLOB",
        "char" or "nchar" or "varchar" or "nvarchar" or "character varying" or "varchar2" or "text" or "ntext" or "clob" or "longtext" or "uuid" or "uniqueidentifier" => "TEXT",
        _ => sourceType
    };

    private static string RenderDb2Type(string type, string length, string sourceType)
    {
        if (IsUnboundedCharacterType(type, length)) return "CLOB";
        return type switch
        {
        "char" or "nchar" => WithLength("CHAR", length),
        "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength("VARCHAR", length),
        "tinyint" or "smallint" or "int2" => "SMALLINT",
        "int" or "integer" or "int4" or "mediumint" => "INTEGER",
        "bigint" or "int8" => "BIGINT",
        "decimal" or "numeric" or "number" or "dec" => WithLength("DECIMAL", length),
        "real" or "float4" => "REAL",
        "float" or "float8" or "double" or "double precision" => "DOUBLE",
        "bit" or "boolean" or "bool" => "BOOLEAN",
        "date" => "DATE",
        "time" => "TIME",
        "datetime" or "datetime2" or "timestamp" or "timestamp with time zone" or "timestamptz" => "TIMESTAMP",
        "text" or "ntext" or "clob" or "longtext" => "CLOB",
        "binary" or "varbinary" or "bytea" or "blob" or "raw" or "long raw" => "BLOB",
        "uuid" or "uniqueidentifier" => "CHAR(36)",
        _ => sourceType
        };
    }

    private static string RenderAccessType(string type, string length, string sourceType)
    {
        if (IsUnboundedCharacterType(type, length)) return "MEMO";
        return type switch
        {
        "char" or "nchar" or "varchar" or "nvarchar" or "character varying" or "varchar2" => WithLength("TEXT", length),
        "tinyint" or "smallint" or "int2" or "int" or "integer" or "int4" or "mediumint" or "bit" or "boolean" or "bool" => "LONG",
        "bigint" or "int8" => "DECIMAL(19,0)",
        "decimal" or "numeric" or "number" or "dec" => WithLength("DECIMAL", length),
        "real" or "float4" => "SINGLE",
        "float" or "float8" or "double" or "double precision" => "DOUBLE",
        "date" or "time" or "datetime" or "datetime2" or "timestamp" or "timestamp with time zone" or "timestamptz" => "DATETIME",
        "text" or "ntext" or "clob" or "longtext" => "MEMO",
        "binary" or "varbinary" or "bytea" or "blob" or "raw" or "long raw" => "LONGBINARY",
        "uuid" or "uniqueidentifier" => "GUID",
        _ => sourceType
        };
    }

    private static bool IsUnboundedCharacterType(string type, string length)
    {
        return type is "char" or "nchar" or "varchar" or "nvarchar" or "character varying" or "varchar2"
            && length.Equals("max", StringComparison.OrdinalIgnoreCase);
    }

    private static string WithLength(string type, string length) => string.IsNullOrWhiteSpace(length)
        ? type
        : $"{type}({length})";

    private static ScriptRenderingDialect ResolveRenderingDialect(DatabaseProviderType connectedProviderType, ScriptDialectOption scriptDialect)
    {
        return scriptDialect switch
        {
            ScriptDialectOption.UseCurrentlySelectedProvider => new ScriptRenderingDialect(connectedProviderType, connectedProviderType, false),
            ScriptDialectOption.AnsiSql => new ScriptRenderingDialect(connectedProviderType, connectedProviderType, true),
            ScriptDialectOption.SqlServer => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.SqlServer, false),
            ScriptDialectOption.PostgreSql => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.PostgreSql, false),
            ScriptDialectOption.Oracle => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.Oracle, false),
            ScriptDialectOption.MySql => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.MySql, false),
            ScriptDialectOption.Sqlite => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.Sqlite, false),
            ScriptDialectOption.IBMDb2 => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.IBMDb2, false),
            ScriptDialectOption.MicrosoftAccess => new ScriptRenderingDialect(connectedProviderType, DatabaseProviderType.MicrosoftAccess, false),
            _ => new ScriptRenderingDialect(connectedProviderType, connectedProviderType, false)
        };
    }

    private readonly record struct ScriptRenderingDialect(
        DatabaseProviderType SourceProviderType,
        DatabaseProviderType ProviderType,
        bool UseAnsiSql)
    {
        public bool IsSqlServerBatchDialect => !UseAnsiSql && ProviderType == DatabaseProviderType.SqlServer;

        public bool RequiresTranslation => UseAnsiSql || ProviderType != SourceProviderType;

        public string DisplayName => UseAnsiSql
            ? "ANSI SQL (SQL-92 subset)"
            : DatabaseProviderCapabilities.GetDisplayName(ProviderType);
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

            if (parts[0].Equals("Trigger", StringComparison.OrdinalIgnoreCase))
            {
                var triggerParts = value.Split('|', 5, StringSplitOptions.TrimEntries);
                if (triggerParts.Length != 5)
                {
                    throw new InvalidOperationException($"Invalid trigger script selection '{value}'.");
                }

                yield return new ScriptExportSelection("Trigger", triggerParts[1], triggerParts[3], 55, triggerParts[2], triggerParts[4]);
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
                "Trigger" => 55,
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

    private sealed record ScriptExportSelection(
        string Kind,
        string SchemaName,
        string ObjectName,
        int KindOrder,
        string? ParentName = null,
        string? Scope = null)
    {
        public string DisplayName
        {
            get
            {
                if (Kind.Equals("Trigger", StringComparison.OrdinalIgnoreCase))
                {
                    var triggerObjectName = string.IsNullOrWhiteSpace(ParentName)
                        ? ObjectName
                        : $"{ParentName}.{ObjectName}";

                    return string.IsNullOrWhiteSpace(SchemaName)
                        ? triggerObjectName
                        : $"{SchemaName}.{triggerObjectName}";
                }

                return string.IsNullOrWhiteSpace(SchemaName) ? ObjectName : $"{SchemaName}.{ObjectName}";
            }
        }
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
