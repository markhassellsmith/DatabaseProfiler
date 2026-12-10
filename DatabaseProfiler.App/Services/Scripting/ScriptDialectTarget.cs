using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Scripting;

public static class ScriptDialectTarget
{
    public static DatabaseProviderType ResolveProvider(DatabaseProviderType sourceProvider, ScriptDialectOption option)
    {
        return option switch
        {
            ScriptDialectOption.SqlServer => DatabaseProviderType.SqlServer,
            ScriptDialectOption.PostgreSql => DatabaseProviderType.PostgreSql,
            ScriptDialectOption.Oracle => DatabaseProviderType.Oracle,
            ScriptDialectOption.MySql => DatabaseProviderType.MySql,
            ScriptDialectOption.Sqlite => DatabaseProviderType.Sqlite,
            ScriptDialectOption.IBMDb2 => DatabaseProviderType.IBMDb2,
            ScriptDialectOption.MicrosoftAccess => DatabaseProviderType.MicrosoftAccess,
            _ => sourceProvider
        };
    }

    public static string GetDisplayName(DatabaseProviderType sourceProvider, ScriptDialectOption option)
    {
        return option == ScriptDialectOption.AnsiSql
            ? "ANSI SQL (SQL-92 subset)"
            : DatabaseProviderCapabilities.GetDisplayName(ResolveProvider(sourceProvider, option));
    }

    public static bool IsSourceDefinitionUntranslated(
        DatabaseProviderType sourceProvider,
        ScriptDialectOption option,
        string objectKind)
    {
        if (option == ScriptDialectOption.UseCurrentlySelectedProvider)
        {
            return false;
        }

        if (sourceProvider == DatabaseProviderType.Sqlite
            && objectKind.Equals("Table", StringComparison.OrdinalIgnoreCase)
            && option is ScriptDialectOption.AnsiSql or ScriptDialectOption.Sqlite)
        {
            return false;
        }

        return true;
    }

    public static string AddSourceDefinitionWarning(
        string script,
        DatabaseProviderType sourceProvider,
        ScriptDialectOption option,
        string objectKind)
    {
        if (objectKind.Equals("View", StringComparison.OrdinalIgnoreCase)
            && option != ScriptDialectOption.UseCurrentlySelectedProvider)
        {
            var translated = ScriptViewTranslator.Translate(script, sourceProvider, option);
            return ScriptMigrationReview.AddReviewHeader(sourceProvider, option, objectKind, script, translated);
        }

        if (!IsSourceDefinitionUntranslated(sourceProvider, option, objectKind))
        {
            return script;
        }

        var sourceName = DatabaseProviderCapabilities.GetDisplayName(sourceProvider);
        var targetName = GetDisplayName(sourceProvider, option);
        var warning = $"-- TRANSLATION REQUIRED: This {objectKind} definition is preserved as {sourceName} source SQL and is not automatically translated for the {targetName} target. Review and adapt it before execution.";
        return ScriptMigrationReview.AddReviewHeader(
            sourceProvider,
            option,
            objectKind,
            script,
            warning + Environment.NewLine + script);
    }
}
