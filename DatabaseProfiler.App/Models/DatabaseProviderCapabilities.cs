namespace DatabaseProfiler.App.Models;

public enum DatabaseFeature
{
    DatabaseListing,
    TableAndColumnDiscovery,
    ObjectBrowser,
    ScriptBrowser,
    Profiling,
    Relationships,
    Constraints,
    Reporting,
    ScriptExport,
    Erd,
    Triggers
}

public static class DatabaseProviderCapabilities
{
    public static bool Supports(DatabaseProviderType providerType, DatabaseFeature feature)
    {
        return providerType switch
        {
            DatabaseProviderType.SqlServer => true,
            DatabaseProviderType.PostgreSql => feature is DatabaseFeature.DatabaseListing
                or DatabaseFeature.TableAndColumnDiscovery
                or DatabaseFeature.ObjectBrowser
                or DatabaseFeature.ScriptBrowser
                or DatabaseFeature.Profiling
                or DatabaseFeature.Reporting
                or DatabaseFeature.ScriptExport
                or DatabaseFeature.Relationships
                or DatabaseFeature.Constraints
                or DatabaseFeature.Erd
                or DatabaseFeature.Triggers,
            DatabaseProviderType.Oracle => feature is DatabaseFeature.DatabaseListing
                or DatabaseFeature.TableAndColumnDiscovery
                or DatabaseFeature.ObjectBrowser
                or DatabaseFeature.ScriptBrowser
                or DatabaseFeature.Relationships
                or DatabaseFeature.Constraints
                or DatabaseFeature.Profiling
                or DatabaseFeature.Reporting
                or DatabaseFeature.ScriptExport
                or DatabaseFeature.Erd
                or DatabaseFeature.Triggers,
            DatabaseProviderType.MySql => feature is DatabaseFeature.DatabaseListing
                or DatabaseFeature.TableAndColumnDiscovery
                or DatabaseFeature.ObjectBrowser
                or DatabaseFeature.ScriptBrowser
                or DatabaseFeature.Profiling
                or DatabaseFeature.Relationships
                or DatabaseFeature.Constraints
                or DatabaseFeature.Reporting
                or DatabaseFeature.ScriptExport
                or DatabaseFeature.Erd
                or DatabaseFeature.Triggers,
            DatabaseProviderType.Sqlite => feature is DatabaseFeature.DatabaseListing
                or DatabaseFeature.TableAndColumnDiscovery
                or DatabaseFeature.ObjectBrowser
                or DatabaseFeature.ScriptBrowser
                or DatabaseFeature.Profiling
                or DatabaseFeature.Relationships
                or DatabaseFeature.Constraints
                or DatabaseFeature.ScriptExport
                or DatabaseFeature.Erd
                or DatabaseFeature.Triggers,
            DatabaseProviderType.MicrosoftAccess => feature is DatabaseFeature.DatabaseListing
                or DatabaseFeature.TableAndColumnDiscovery
                or DatabaseFeature.ObjectBrowser
                or DatabaseFeature.ScriptBrowser
                or DatabaseFeature.Relationships
                or DatabaseFeature.Constraints
                or DatabaseFeature.Profiling
                or DatabaseFeature.Reporting
                or DatabaseFeature.ScriptExport
                or DatabaseFeature.Erd,
            DatabaseProviderType.IBMDb2 => feature is DatabaseFeature.DatabaseListing
                or DatabaseFeature.TableAndColumnDiscovery
                or DatabaseFeature.ObjectBrowser
                or DatabaseFeature.ScriptBrowser
                or DatabaseFeature.Relationships
                or DatabaseFeature.Constraints
                or DatabaseFeature.Profiling
                or DatabaseFeature.Reporting
                or DatabaseFeature.ScriptExport
                or DatabaseFeature.Erd
                or DatabaseFeature.Triggers,
            _ => false
        };
    }

    public static bool SupportsObjectSchemas(DatabaseProviderType providerType)
    {
        return providerType switch
        {
            DatabaseProviderType.MicrosoftAccess => false,
            DatabaseProviderType.Sqlite => false,
            _ => true
        };
    }

    public static string GetDisplayName(DatabaseProviderType providerType)
    {
        return providerType switch
        {
            DatabaseProviderType.SqlServer => "SQL Server",
            DatabaseProviderType.PostgreSql => "PostgreSQL",
            DatabaseProviderType.Oracle => "Oracle",
            DatabaseProviderType.MySql => "MySQL",
            DatabaseProviderType.Sqlite => "SQLite",
            DatabaseProviderType.IBMDb2 => "IBM Db2",
            DatabaseProviderType.MicrosoftAccess => "Microsoft Access",
            _ => providerType.ToString()
        };
    }
}
