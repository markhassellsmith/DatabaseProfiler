using System.Text;
using System.Text.RegularExpressions;
using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Scripting;

public static class ScriptViewTranslator
{
    private static readonly Regex CreateViewRegex = new(
        @"^\s*CREATE\s+(?:OR\s+REPLACE\s+)?VIEW\s+(?<name>.+?)\s+AS\s+(?<body>.*?);?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex SqlServerTopRegex = new(
        @"\bSELECT\s+(?<distinct>DISTINCT\s+)?TOP\s*(?:\(\s*)?(?<count>\d+)\s*\)?\s+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OffsetFetchRegex = new(
        @"\s+OFFSET\s+(?<offset>\d+)\s+ROWS\s+FETCH\s+(?:FIRST|NEXT)\s+(?<count>\d+)\s+ROWS\s+ONLY\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.RightToLeft);
    private static readonly Regex LimitOffsetRegex = new(
        @"\s+LIMIT\s+(?<count>\d+)\s+OFFSET\s+(?<offset>\d+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MysqlLimitRegex = new(
        @"\s+LIMIT\s+(?<offset>\d+)\s*,\s*(?<count>\d+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PostgreSqlCastRegex = new(
        @"(?<expression>\b[A-Za-z_][A-Za-z0-9_]*|""(?:""""|[^""])+""|\[(?:\]\]|[^\]])+\]|`(?:``|[^`])+`)::(?<type>smallint|integer|bigint|int|numeric|decimal|real|double\s+precision|boolean|date|time|timestamp|timestamptz|text|varchar|char)(?:\((?<parameters>\d+(?:\s*,\s*\d+)?)\))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MysqlConvertRegex = new(
        @"\bCONVERT\s*\(\s*(?<expression>[^,()]+)\s*,\s*(?<type>SIGNED(?:\s+INTEGER)?|UNSIGNED(?:\s+INTEGER)?|CHAR(?:\s*\(\s*\d+\s*\))?|DECIMAL(?:\s*\(\s*\d+\s*(?:,\s*\d+\s*)?\))?|BINARY)\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Translate(
        string sourceScript,
        DatabaseProviderType sourceProvider,
        ScriptDialectOption targetOption)
    {
        if (targetOption == ScriptDialectOption.UseCurrentlySelectedProvider)
        {
            return sourceScript;
        }

        var targetProvider = ScriptDialectTarget.ResolveProvider(sourceProvider, targetOption);
        var targetName = ScriptDialectTarget.GetDisplayName(sourceProvider, targetOption);
        var match = CreateViewRegex.Match(sourceScript);
        if (!match.Success)
        {
            return AddWarning(sourceScript, $"Automatic view translation was not attempted because the CREATE VIEW wrapper could not be parsed. Review the complete {DatabaseProviderCapabilities.GetDisplayName(sourceProvider)} definition before execution on {targetName}.");
        }

        var objectName = TranslateQualifiedIdentifier(match.Groups["name"].Value, sourceProvider, targetProvider, targetOption);
        var body = TranslateBody(match.Groups["body"].Value.Trim(), sourceProvider, targetProvider, targetOption);
        var wrapper = targetProvider == DatabaseProviderType.Sqlite
            ? "CREATE VIEW"
            : "CREATE OR REPLACE VIEW";

        var translated = $"{wrapper} {objectName} AS{Environment.NewLine}{body.TrimEnd(';')};";
        return AddWarning(
            translated,
            $"PARTIAL TRANSLATION: The view wrapper, identifier quoting, common functions, simple casts, and recognized pagination were rendered for {targetName}. Review the query body, data types, expressions, and result semantics before execution.");
    }

    private static string AddWarning(string script, string message)
    {
        return "-- " + message + Environment.NewLine + script;
    }

    private static string TranslateQualifiedIdentifier(
        string qualifiedIdentifier,
        DatabaseProviderType sourceProvider,
        DatabaseProviderType targetProvider,
        ScriptDialectOption targetOption)
    {
        var parts = SplitQualifiedIdentifier(qualifiedIdentifier.Trim());
        return string.Join('.', parts.Select(part => QuoteIdentifier(UnquoteIdentifier(part, sourceProvider), targetProvider, targetOption)));
    }

    private static IReadOnlyList<string> SplitQualifiedIdentifier(string value)
    {
        var parts = new List<string>();
        var builder = new StringBuilder();
        char? quoteEnd = null;
        foreach (var character in value)
        {
            if (quoteEnd is null)
            {
                if (character is '[' or '"' or '`')
                {
                    quoteEnd = character == '[' ? ']' : character;
                }

                if (character == '.')
                {
                    parts.Add(builder.ToString().Trim());
                    builder.Clear();
                    continue;
                }
            }
            else if (character == quoteEnd)
            {
                quoteEnd = null;
            }

            builder.Append(character);
        }

        if (builder.Length > 0)
        {
            parts.Add(builder.ToString().Trim());
        }

        return parts.Where(part => part.Length > 0).ToArray();
    }

    private static string UnquoteIdentifier(string value, DatabaseProviderType provider)
    {
        var trimmed = value.Trim();
        if (provider is DatabaseProviderType.SqlServer or DatabaseProviderType.MicrosoftAccess
            && trimmed.Length >= 2
            && trimmed[0] == '['
            && trimmed[^1] == ']')
        {
            return trimmed[1..^1].Replace("]]", "]", StringComparison.Ordinal);
        }

        if (trimmed.Length >= 2 && trimmed[0] == '`' && trimmed[^1] == '`')
        {
            return trimmed[1..^1].Replace("``", "`", StringComparison.Ordinal);
        }

        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        }

        return trimmed;
    }

    private static string QuoteIdentifier(string value, DatabaseProviderType provider, ScriptDialectOption targetOption)
    {
        if (targetOption == ScriptDialectOption.AnsiSql
            || provider is DatabaseProviderType.PostgreSql
                or DatabaseProviderType.Oracle
                or DatabaseProviderType.Sqlite
                or DatabaseProviderType.IBMDb2)
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        if (provider == DatabaseProviderType.MySql)
        {
            return $"`{value.Replace("`", "``", StringComparison.Ordinal)}`";
        }

        return $"[{value.Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    private static string TranslateBody(
        string body,
        DatabaseProviderType sourceProvider,
        DatabaseProviderType targetProvider,
        ScriptDialectOption targetOption)
    {
        var translated = TranslateIdentifierTokens(body, sourceProvider, targetProvider, targetOption);
        translated = sourceProvider switch
        {
            DatabaseProviderType.SqlServer => translated
                .Replace("GETDATE()", "CURRENT_TIMESTAMP", StringComparison.OrdinalIgnoreCase)
                .Replace("ISNULL(", "COALESCE(", StringComparison.OrdinalIgnoreCase)
                .Replace("LEN(", "CHAR_LENGTH(", StringComparison.OrdinalIgnoreCase),
            DatabaseProviderType.PostgreSql => PostgreSqlCastRegex.Replace(
                translated,
                match => $"CAST({match.Groups["expression"].Value} AS {NormalizeCastType(ComposeCastType(match), targetProvider, targetOption)})"),
            DatabaseProviderType.Oracle => translated
                .Replace("NVL(", "COALESCE(", StringComparison.OrdinalIgnoreCase)
                .Replace("SYSDATE", "CURRENT_TIMESTAMP", StringComparison.OrdinalIgnoreCase),
            DatabaseProviderType.MySql => MysqlConvertRegex.Replace(
                translated
                    .Replace("IFNULL(", "COALESCE(", StringComparison.OrdinalIgnoreCase)
                    .Replace("NOW()", "CURRENT_TIMESTAMP", StringComparison.OrdinalIgnoreCase),
                match => $"CAST({match.Groups["expression"].Value} AS {NormalizeCastType(match.Groups["type"].Value, targetProvider, targetOption)})"),
            _ => translated
        };

        return TranslatePagination(translated.TrimEnd().TrimEnd(';'), sourceProvider, targetProvider, targetOption);
    }

    private static string TranslatePagination(
        string query,
        DatabaseProviderType sourceProvider,
        DatabaseProviderType targetProvider,
        ScriptDialectOption targetOption)
    {
        var usesSqlServerFetch = !targetOptionIsAnsi(targetOption) && targetProvider == DatabaseProviderType.SqlServer;

        if (sourceProvider == DatabaseProviderType.SqlServer)
        {
            var topMatch = SqlServerTopRegex.Match(query);
            if (topMatch.Success && !usesSqlServerFetch && targetProvider != DatabaseProviderType.MicrosoftAccess)
            {
                var distinct = topMatch.Groups["distinct"].Success ? "DISTINCT " : string.Empty;
                query = SqlServerTopRegex.Replace(query, $"SELECT {distinct}", 1) + $" LIMIT {topMatch.Groups["count"].Value}";
            }

            var offsetMatch = OffsetFetchRegex.Match(query);
            if (offsetMatch.Success && !usesSqlServerFetch && targetProvider != DatabaseProviderType.Oracle && targetProvider != DatabaseProviderType.MicrosoftAccess)
            {
                query = query.Remove(offsetMatch.Index, offsetMatch.Length);
                query += $" LIMIT {offsetMatch.Groups["count"].Value} OFFSET {offsetMatch.Groups["offset"].Value}";
            }
        }

        if (sourceProvider == DatabaseProviderType.MySql
            && (targetOption == ScriptDialectOption.AnsiSql || targetProvider != DatabaseProviderType.MySql))
        {
            var mysqlLimitMatch = MysqlLimitRegex.Match(query);
            if (mysqlLimitMatch.Success)
            {
                query = query.Remove(mysqlLimitMatch.Index, mysqlLimitMatch.Length);
                if (usesSqlServerFetch)
                {
                    return query + $" OFFSET {mysqlLimitMatch.Groups["offset"].Value} ROWS FETCH NEXT {mysqlLimitMatch.Groups["count"].Value} ROWS ONLY";
                }

                return query + $" LIMIT {mysqlLimitMatch.Groups["count"].Value} OFFSET {mysqlLimitMatch.Groups["offset"].Value}";
            }
        }

        if (sourceProvider != DatabaseProviderType.SqlServer && usesSqlServerFetch)
        {
            var limitOffsetMatch = LimitOffsetRegex.Match(query);
            if (limitOffsetMatch.Success)
            {
                query = query.Remove(limitOffsetMatch.Index, limitOffsetMatch.Length);
                return query + $" OFFSET {limitOffsetMatch.Groups["offset"].Value} ROWS FETCH NEXT {limitOffsetMatch.Groups["count"].Value} ROWS ONLY";
            }

            var mysqlLimitMatch = MysqlLimitRegex.Match(query);
            if (mysqlLimitMatch.Success)
            {
                query = query.Remove(mysqlLimitMatch.Index, mysqlLimitMatch.Length);
                return query + $" OFFSET {mysqlLimitMatch.Groups["offset"].Value} ROWS FETCH NEXT {mysqlLimitMatch.Groups["count"].Value} ROWS ONLY";
            }
        }

        return query;
    }

    private static bool targetOptionIsAnsi(ScriptDialectOption targetOption)
    {
        return targetOption == ScriptDialectOption.AnsiSql;
    }

    private static string ComposeCastType(Match match)
    {
        var parameters = match.Groups["parameters"];
        return parameters.Success
            ? $"{match.Groups["type"].Value}({parameters.Value})"
            : match.Groups["type"].Value;
    }

    private static string NormalizeCastType(string sourceType, DatabaseProviderType targetProvider, ScriptDialectOption targetOption)
    {
        var type = sourceType.Trim();
        if (targetOption == ScriptDialectOption.AnsiSql)
        {
            if (type.StartsWith("SIGNED", StringComparison.OrdinalIgnoreCase)
                || type.StartsWith("UNSIGNED", StringComparison.OrdinalIgnoreCase)) return "INTEGER";
            return type.Equals("CHAR", StringComparison.OrdinalIgnoreCase) || type.StartsWith("CHAR(", StringComparison.OrdinalIgnoreCase)
                ? "CHAR" + type[4..]
                : type;
        }

        return targetProvider switch
        {
            DatabaseProviderType.SqlServer when type.Contains("CHAR", StringComparison.OrdinalIgnoreCase) => type.ToLowerInvariant().Replace("char", "varchar", StringComparison.Ordinal),
            DatabaseProviderType.Oracle when type.StartsWith("SIGNED", StringComparison.OrdinalIgnoreCase) || type.StartsWith("UNSIGNED", StringComparison.OrdinalIgnoreCase) => "NUMBER(19)",
            DatabaseProviderType.PostgreSql when type.StartsWith("SIGNED", StringComparison.OrdinalIgnoreCase) || type.StartsWith("UNSIGNED", StringComparison.OrdinalIgnoreCase) => "BIGINT",
            DatabaseProviderType.MySql when type.StartsWith("SIGNED", StringComparison.OrdinalIgnoreCase) || type.StartsWith("UNSIGNED", StringComparison.OrdinalIgnoreCase) => "SIGNED",
            _ => type
        };
    }

    private static string TranslateIdentifierTokens(
        string value,
        DatabaseProviderType sourceProvider,
        DatabaseProviderType targetProvider,
        ScriptDialectOption targetOption)
    {
        var builder = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '\'')
            {
                AppendStringLiteral(builder, value, ref index);
                continue;
            }

            var endCharacter = character switch
            {
                '[' when sourceProvider is DatabaseProviderType.SqlServer or DatabaseProviderType.MicrosoftAccess => ']',
                '`' when sourceProvider == DatabaseProviderType.MySql => '`',
                '"' when sourceProvider is DatabaseProviderType.PostgreSql or DatabaseProviderType.Oracle or DatabaseProviderType.Sqlite or DatabaseProviderType.IBMDb2 => '"',
                _ => '\0'
            };
            if (endCharacter == '\0')
            {
                builder.Append(character);
                continue;
            }

            var endIndex = FindClosingDelimiter(value, index + 1, endCharacter);
            if (endIndex < 0)
            {
                builder.Append(character);
                continue;
            }

            var identifierToken = value[index..(endIndex + 1)];
            builder.Append(QuoteIdentifier(UnquoteIdentifier(identifierToken, sourceProvider), targetProvider, targetOption));
            index = endIndex;
        }

        return builder.ToString();
    }

    private static void AppendStringLiteral(StringBuilder builder, string value, ref int index)
    {
        builder.Append('\'');
        while (++index < value.Length)
        {
            builder.Append(value[index]);
            if (value[index] != '\'') continue;
            if (index + 1 < value.Length && value[index + 1] == '\'')
            {
                builder.Append(value[++index]);
                continue;
            }

            return;
        }
    }

    private static int FindClosingDelimiter(string value, int startIndex, char delimiter)
    {
        for (var index = startIndex; index < value.Length; index++)
        {
            if (value[index] != delimiter) continue;
            if (index + 1 < value.Length && value[index + 1] == delimiter && delimiter != ']')
            {
                index++;
                continue;
            }

            return index;
        }

        return -1;
    }

    }
