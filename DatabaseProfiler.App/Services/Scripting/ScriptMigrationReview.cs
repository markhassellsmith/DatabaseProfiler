using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Scripting;

public static class ScriptMigrationReview
{
    public static IReadOnlyList<string> Analyze(
        DatabaseProviderType sourceProvider,
        ScriptDialectOption targetOption,
        string objectKind,
        string sourceScript,
        string renderedScript)
    {
        var notes = new List<string>();
        var sameTarget = targetOption == ScriptDialectOption.UseCurrentlySelectedProvider
            || (!IsAnsi(targetOption) && ScriptDialectTarget.ResolveProvider(sourceProvider, targetOption) == sourceProvider);

        if (sameTarget)
        {
            notes.Add("Native: no cross-provider translation requested.");
            return notes;
        }

        var targetName = ScriptDialectTarget.GetDisplayName(sourceProvider, targetOption);
        if (objectKind.Equals("Table", StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"Translated: common table DDL rendered for {targetName}.");
            if (ContainsAny(sourceScript, " DEFAULT ", " COLLATE ", " COMPUTED ", " GENERATED "))
            {
                notes.Add("Manual review: defaults, collations, computed columns, and generated expressions may be provider-specific.");
            }

            return notes;
        }

        if (objectKind.Equals("View", StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"Partially translated: view wrapper, identifier quoting, selected functions, casts, and pagination rendered for {targetName}.");
            if (ContainsAny(sourceScript, "ROWNUM", "CONNECT BY", "MODEL ", "MATCH_RECOGNIZE", "QUALIFY", "TOP ", "ILIKE", "::", ":::", "DECODE(", "CONVERT(", "DATEADD(", "DATEPART("))
            {
                notes.Add("Manual review: recognized provider-specific view syntax remains and must be validated against the target.");
            }

            return notes;
        }

        notes.Add($"Preserved: the {objectKind} remains {DatabaseProviderCapabilities.GetDisplayName(sourceProvider)} source syntax.");
        notes.Add(GetRoutineReviewNote(sourceProvider, objectKind));
        notes.Add("Manual review: procedural control flow, parameters, transaction behavior, return types, and error handling must be migrated explicitly.");
        return notes;
    }

    public static string AddReviewHeader(
        DatabaseProviderType sourceProvider,
        ScriptDialectOption targetOption,
        string objectKind,
        string sourceScript,
        string renderedScript)
    {
        var notes = Analyze(sourceProvider, targetOption, objectKind, sourceScript, renderedScript);
        if (notes.All(note => !note.StartsWith("Manual review:", StringComparison.Ordinal)
            && !note.StartsWith("Preserved:", StringComparison.Ordinal)
            && !note.StartsWith("Partially translated:", StringComparison.Ordinal)))
        {
            return renderedScript;
        }

        return string.Join(Environment.NewLine, notes.Select(note => "-- MIGRATION REVIEW: " + note))
            + Environment.NewLine
            + renderedScript;
    }

    private static string GetRoutineReviewNote(DatabaseProviderType provider, string objectKind)
    {
        return provider switch
        {
            DatabaseProviderType.SqlServer => "Manual review: T-SQL constructs may include batches, T-SQL variables, TRY/CATCH, temp tables, @@values, and SQL Server system functions.",
            DatabaseProviderType.PostgreSql => "Manual review: PostgreSQL PL/pgSQL, dollar-quoted bodies, OUT parameters, record/array/JSON types, and RETURNING behavior require target-specific redesign.",
            DatabaseProviderType.Oracle => "Manual review: PL/SQL packages, cursors, exceptions, autonomous transactions, collections, %TYPE anchors, and sequence behavior require target-specific redesign.",
            DatabaseProviderType.MySql => "Manual review: MySQL delimiters, session variables, handlers, prepared statements, and AUTO_INCREMENT or collation behavior require target-specific redesign.",
            DatabaseProviderType.IBMDb2 => "Manual review: Db2 SQL PL compound statements, handlers, condition names, cursors, and result sets require target-specific redesign.",
            DatabaseProviderType.MicrosoftAccess => $"Manual review: Access {objectKind} behavior can include VBA, macros, parameter prompts, DAO forms, and report-specific expressions that have no direct SQL equivalent.",
            DatabaseProviderType.Sqlite => $"Manual review: SQLite {objectKind} behavior may rely on triggers, user-defined functions, PRAGMA state, or dynamic typing.",
            _ => $"Manual review: the source {objectKind} requires target-specific migration."
        };
    }

    private static bool ContainsAny(string source, params string[] tokens)
    {
        return tokens.Any(token => source.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAnsi(ScriptDialectOption option) => option == ScriptDialectOption.AnsiSql;
}
