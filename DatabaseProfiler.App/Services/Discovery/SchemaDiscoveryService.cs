using System.Text;
using System.Text.RegularExpressions;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Scripting;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Discovery;

public sealed class SchemaDiscoveryService
{
    private readonly IDatabaseMetadataProviderResolver _providerResolver;

    public SchemaDiscoveryService(IDatabaseMetadataProviderResolver providerResolver)
    {
        _providerResolver = providerResolver;
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverTablesAsync(connection, databaseName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyCollection<string>? selectedSchemas,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        if (selectedSchemas is null || selectedSchemas.Count == 0)
        {
            return await DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
        }

        if (connection.ProviderType != DatabaseProviderType.SqlServer)
        {
            var discovered = await DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
            return ApplySchemaScopeFilter(discovered, selectedSchemas);
        }

        try
        {
            return await SqlServerObjectAndScriptDiscovery.DiscoverObjectBrowserAsync(
                connection,
                databaseName,
                selectedSchemas,
                cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new DatabaseMetadataProviderException("Object discovery failed.", ex);
        }
    }

    public async Task<IReadOnlyList<string>> DiscoverSchemaScopesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        if (connection.ProviderType == DatabaseProviderType.SqlServer)
        {
            return await SqlServerTableAndColumnDiscovery.LoadSchemaScopesAsync(connection, databaseName, cancellationToken);
        }

        var browser = await DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
        return CollectSchemaScopes(browser);
    }

    public static IReadOnlyList<string> CollectSchemaScopes(SchemaBrowserViewModel browser)
    {
        return browser.Tables.Select(item => item.SchemaName)
            .Concat(browser.Views.Select(item => item.SchemaName))
            .Concat(browser.Functions.Select(item => item.SchemaName))
            .Concat(browser.StoredProcedures.Select(item => item.SchemaName))
            .Concat(browser.UserDefinedTypes.Select(item => item.SchemaName))
            .Where(schema => !string.IsNullOrWhiteSpace(schema))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(schema => schema, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static SchemaBrowserViewModel ApplySchemaScopeFilter(SchemaBrowserViewModel model, IReadOnlyCollection<string> selectedScopes)
    {
        var selectedSchemaSet = new HashSet<string>(selectedScopes, StringComparer.OrdinalIgnoreCase);
        var tables = model.Tables.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var views = model.Views.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var functions = model.Functions.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var storedProcedures = model.StoredProcedures.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var userDefinedTypes = model.UserDefinedTypes.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();
        var objectLevelTriggers = model.ObjectLevelTriggers.Where(item => selectedSchemaSet.Contains(item.SchemaName)).ToArray();

        return new SchemaBrowserViewModel
        {
            ServerName = model.ServerName,
            DatabaseName = model.DatabaseName,
            ColumnCount = model.ColumnCount,
            SelectedTableSchemaName = model.SelectedTableSchemaName,
            SelectedTableName = model.SelectedTableName,
            FunctionCount = functions.Length,
            StoredProcedureCount = storedProcedures.Length,
            TableCount = tables.Length,
            Columns = model.Columns,
            Functions = functions,
            StoredProcedures = storedProcedures,
            Tables = tables,
            Views = views,
            ViewCount = views.Length,
            UserDefinedTypes = userDefinedTypes,
            UserDefinedTypeCount = userDefinedTypes.Length,
            ObjectLevelTriggers = objectLevelTriggers,
            ObjectLevelTriggerCount = objectLevelTriggers.Length,
            DatabaseLevelTriggers = model.DatabaseLevelTriggers,
            DatabaseLevelTriggerCount = model.DatabaseLevelTriggerCount,
            ServerLevelTriggers = model.ServerLevelTriggers,
            ServerLevelTriggerCount = model.ServerLevelTriggerCount,
            AccessForms = model.AccessForms,
            AccessReports = model.AccessReports
        };
    }

    public async Task<SchemaBrowserViewModel> DiscoverColumnBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string? selectedTableSchemaName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        var tables = await DiscoverTablesAsync(connection, databaseName, cancellationToken);
        return await DiscoverColumnBrowserAsync(connection, databaseName, tables, selectedTableSchemaName, selectedTableName, cancellationToken);
    }

    public async Task<SchemaBrowserViewModel> DiscoverColumnBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        IReadOnlyList<SchemaTableModel> tables,
        string? selectedTableSchemaName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        ArgumentNullException.ThrowIfNull(tables);

        var selectedTable = ResolveSelectedTable(tables, selectedTableSchemaName, selectedTableName);

        var columns = selectedTable is null
            ? []
            : await _providerResolver.Resolve(connection).DiscoverColumnsAsync(connection, databaseName, selectedTable.SchemaName, selectedTable.Name, cancellationToken);

        return new SchemaBrowserViewModel
        {
            ColumnCount = columns.Count,
            Columns = columns,
            DatabaseName = databaseName,
            ServerName = connection.ServerName,
            SelectedTableSchemaName = selectedTable?.SchemaName,
            SelectedTableName = selectedTable?.Name,
            TableCount = tables.Count,
            Tables = tables
        };
    }

    public async Task<ScriptBrowserViewModel> DiscoverScriptBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        return await DiscoverScriptBrowserAsync(
            connection,
            databaseName,
            objectKind,
            objectSchemaName,
            objectName,
            ScriptDialectOption.UseCurrentlySelectedProvider,
            cancellationToken);
    }

    public async Task<ScriptBrowserViewModel> DiscoverScriptBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        ScriptDialectOption scriptDialect,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectKind))
        {
            throw new InvalidOperationException("An object kind is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectName))
        {
            throw new InvalidOperationException("An object name is required before script discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        var sourceScript = await provider.DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, cancellationToken);
        var script = await DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, scriptDialect, cancellationToken);
        var scriptLines = SplitScriptLines(script);

        return new ScriptBrowserViewModel
        {
            DatabaseName = databaseName,
            ObjectKindLabel = GetObjectKindLabel(objectKind),
            ObjectName = objectName,
            ObjectSchemaName = objectSchemaName,
            ScriptLines = scriptLines,
            SourceScriptLines = SplitScriptLines(sourceScript),
            MigrationReviewNotes = ScriptMigrationReview.Analyze(
                connection.ProviderType,
                scriptDialect,
                objectKind,
                sourceScript ?? string.Empty,
                script ?? string.Empty),
            ScriptStatusMessage = scriptLines.Count == 0
                ? BuildUnavailableScriptMessage(connection.ProviderType)
                : null,
            ServerName = connection.ServerName
        };
    }

    public async Task<ScriptBrowserViewModel> DiscoverAccessObjectSummaryAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectName,
        CancellationToken cancellationToken)
    {
        var script = await DiscoverObjectScriptAsync(connection, databaseName, objectKind, string.Empty, objectName, cancellationToken);
        if (string.IsNullOrWhiteSpace(script))
        {
            return new ScriptBrowserViewModel
            {
                DatabaseName = databaseName,
                ObjectKindLabel = GetObjectKindLabel(objectKind),
                ObjectName = objectName,
                ServerName = connection.ServerName,
                ScriptStatusMessage = "No definition was available to summarize."
            };
        }

        var summary = MicrosoftAccessObjectSummaryService.CreateSummary(
            script,
            connection.ServerName!,
            GetObjectKindLabel(objectKind),
            objectName);

        return new ScriptBrowserViewModel
        {
            DatabaseName = databaseName,
            ObjectKindLabel = GetObjectKindLabel(objectKind),
            ObjectName = objectName,
            ScriptLines = SplitScriptLines(summary),
            ServerName = connection.ServerName
        };
    }

    public Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        return DiscoverObjectScriptAsync(
            connection,
            databaseName,
            objectKind,
            objectSchemaName,
            objectName,
            ScriptDialectOption.UseCurrentlySelectedProvider,
            cancellationToken);
    }

    public async Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        ScriptDialectOption scriptDialect,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectKind))
        {
            throw new InvalidOperationException("An object kind is required before script discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(objectName))
        {
            throw new InvalidOperationException("An object name is required before script discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        var script = await provider.DiscoverObjectScriptAsync(connection, databaseName, objectKind, objectSchemaName, objectName, scriptDialect, cancellationToken);
        return string.IsNullOrWhiteSpace(script)
            ? script
            : ScriptDialectTarget.AddSourceDefinitionWarning(script, connection.ProviderType, scriptDialect, objectKind);
    }

    public async Task<SchemaBrowserViewModel> DiscoverAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string? selectedTableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var objectBrowser = await DiscoverObjectBrowserAsync(connection, databaseName, cancellationToken);
        var columnBrowser = await DiscoverColumnBrowserAsync(connection, databaseName, objectBrowser.Tables, null, selectedTableName, cancellationToken);

        return new SchemaBrowserViewModel
        {
            ColumnCount = columnBrowser.ColumnCount,
            Columns = columnBrowser.Columns,
            DatabaseName = databaseName,
            ServerName = connection.ServerName,
            FunctionCount = objectBrowser.FunctionCount,
            Functions = objectBrowser.Functions,
            SelectedTableName = columnBrowser.SelectedTableName,
            StoredProcedureCount = objectBrowser.StoredProcedureCount,
            StoredProcedures = objectBrowser.StoredProcedures,
            TableCount = objectBrowser.TableCount,
            Tables = objectBrowser.Tables,
            ViewCount = objectBrowser.ViewCount,
            Views = objectBrowser.Views,
            UserDefinedTypeCount = objectBrowser.UserDefinedTypeCount,
            UserDefinedTypes = objectBrowser.UserDefinedTypes,
            AccessForms = objectBrowser.AccessForms,
            AccessReports = objectBrowser.AccessReports
        };
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverRelationshipsAsync(connection, databaseName, cancellationToken);
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(connection.ServerName))
        {
            throw new InvalidOperationException("A server name is required before schema discovery can run.");
        }

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("A database name is required before schema discovery can run.");
        }

        var provider = _providerResolver.Resolve(connection);
        return await provider.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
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

    private static string BuildUnavailableScriptMessage(DatabaseProviderType providerType)
    {
        return providerType == DatabaseProviderType.Oracle
            ? "No script or definition text is available for this object. It may be Oracle-managed or protected from the connected account."
            : "No script or definition text is available for this object. The connected account may not have visibility to its definition.";
    }

    private static string GetObjectKindLabel(string objectKind)
    {
        return objectKind.Trim().ToLowerInvariant() switch
        {
            "view" => "View",
            "query" => "Query",
            "function" => "Function",
            "macro" => "Macro",
            "storedprocedure" => "Stored Procedure",
            "module" => "Module",
            "form" => "Form",
            "report" => "Report",
            "userdefinedtype" => "User-Defined Type",
            _ => objectKind
        };
    }

    private static IReadOnlyList<ScriptLineModel> SplitScriptLines(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return [];
        }

        var normalizedScript = script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        normalizedScript = normalizedScript.Replace("\\r\\n", "\n", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\t", "\t", StringComparison.Ordinal);
        normalizedScript = FormatSqlLinesForDisplay(normalizedScript);

        var lines = normalizedScript.Split('\n');
        var items = new List<ScriptLineModel>(lines.Length);

        for (var i = 0; i < lines.Length; i++)
        {
            items.Add(new ScriptLineModel
            {
                LineNumber = i + 1,
                Text = lines[i]
            });
        }

        return items;
    }

    private static string FormatSqlLinesForDisplay(string script)
    {
        return string.Join('\n', script.Split('\n').Select(line =>
            Regex.IsMatch(line, "\\bSELECT\\b.*\\bFROM\\b|\\bFROM\\b.*\\b(?:JOIN|WHERE|ORDER\\s+BY|GROUP\\s+BY)\\b", RegexOptions.IgnoreCase)
                ? FormatSingleLineSqlForDisplay(line)
                : line));
    }

    private static string FormatSingleLineSqlForDisplay(string script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return string.Empty;
        }

        var formatted = Regex.Replace(script.Trim(), "\\s+", " ");

        string[] breakKeywords =
        [
            "CREATE OR REPLACE VIEW",
            "CREATE VIEW",
            "AS SELECT",
            "SELECT",
            "ORDER BY",
            "GROUP BY",
            "LEFT JOIN",
            "RIGHT JOIN",
            "INNER JOIN",
            "FULL JOIN",
            "CROSS JOIN",
            "JOIN",
            "FROM",
            "WHERE",
            "HAVING",
            "UNION ALL",
            "UNION",
            "LIMIT"
        ];

        foreach (var keyword in breakKeywords)
        {
            var pattern = keyword == "JOIN"
                ? "(?<!\\n)(?<!LEFT )(?<!RIGHT )(?<!FULL )(?<!INNER )(?<!CROSS )\\bJOIN\\b"
                : $"(?<!\\n)\\b{Regex.Escape(keyword)}\\b";

            formatted = Regex.Replace(
                formatted,
                pattern,
                match => $"\n{match.Value}",
                RegexOptions.IgnoreCase);
        }

        formatted = SplitSelectListForDisplay(formatted);
        formatted = Regex.Replace(formatted, "\\n+", "\n").Trim();
        return formatted;
    }

    private static string SplitSelectListForDisplay(string formatted)
    {
        var selectMatch = Regex.Match(formatted, "\\bSELECT\\b", RegexOptions.IgnoreCase);
        var fromMatch = Regex.Match(formatted, "\\bFROM\\b", RegexOptions.IgnoreCase);

        if (!selectMatch.Success || !fromMatch.Success || fromMatch.Index <= selectMatch.Index)
        {
            return formatted;
        }

        var selectStart = selectMatch.Index + selectMatch.Length;
        var selectList = formatted[selectStart..fromMatch.Index].Trim();
        if (!selectList.Contains(','))
        {
            return formatted;
        }

        var splitList = SplitTopLevelCommas(selectList);
        return string.Concat(
            formatted[..selectStart],
            "\n    ",
            splitList,
            "\n",
            formatted[fromMatch.Index..]);
    }

    private static string SplitTopLevelCommas(string selectList)
    {
        var result = new StringBuilder(selectList.Length + 32);
        var parenthesisDepth = 0;
        char? quote = null;

        for (var index = 0; index < selectList.Length; index++)
        {
            var current = selectList[index];

            if (quote.HasValue)
            {
                result.Append(current);

                if (current == quote.Value)
                {
                    if (index + 1 < selectList.Length && selectList[index + 1] == quote.Value)
                    {
                        result.Append(selectList[++index]);
                    }
                    else if (index == 0 || selectList[index - 1] != '\\')
                    {
                        quote = null;
                    }
                }

                continue;
            }

            if (current is '\'' or '"' or '`')
            {
                quote = current;
                result.Append(current);
                continue;
            }

            switch (current)
            {
                case '(':
                    parenthesisDepth++;
                    result.Append(current);
                    break;
                case ')':
                    parenthesisDepth = Math.Max(0, parenthesisDepth - 1);
                    result.Append(current);
                    break;
                case ',' when parenthesisDepth == 0:
                    result.Append(",\n    ");
                    while (index + 1 < selectList.Length && char.IsWhiteSpace(selectList[index + 1]))
                    {
                        index++;
                    }
                    break;
                default:
                    result.Append(current);
                    break;
            }
        }

        return result.ToString();
    }
}
