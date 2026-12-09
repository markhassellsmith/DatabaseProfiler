using System.Text.Json;
using DatabaseProfiler.App.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;

namespace DatabaseProfiler.App.Services.Connections;

public sealed class ConnectionSessionModel
{
    public AuthenticationMethod AuthenticationMethod { get; set; }

    public DatabaseProviderType ProviderType { get; set; } = DatabaseProviderType.SqlServer;

    public string? ColumnBrowserSortColumn { get; set; }

    public bool ColumnBrowserSortDescending { get; set; }

    public string? ProfilingSortColumn { get; set; }

    public bool ProfilingSortDescending { get; set; }

    public string? Password { get; set; }

    public string? SelectedDatabaseName { get; set; }

    public string? SelectedSchemaScope { get; set; }

    public bool SchemaScopeIsInitialized { get; set; }

    public string? SelectedObjectKind { get; set; }

    public string? SelectedObjectSchemaName { get; set; }

    public string? SelectedObjectName { get; set; }

    public string? SelectedColumnName { get; set; }

    public string[] SelectedReportTableValues { get; set; } = Array.Empty<string>();

    public Dictionary<string, string[]> SelectedTableValuesByDatabase { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, long> TableRowCountCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IncludeTableProfileInfo { get; set; } = true;

    public string? ServerName { get; set; }

    public string? UserName { get; set; }

    public string BuildConnectionString(string? initialCatalog = "master")
    {
        return ProviderType switch
        {
            DatabaseProviderType.Sqlite => BuildSqliteConnectionString(),
            _ => BuildSqlServerConnectionString(initialCatalog)
        };
    }

    private string BuildSqliteConnectionString()
    {
        if (string.IsNullOrWhiteSpace(ServerName))
        {
            throw new InvalidOperationException("SQLite database file path is required (ServerName must be set to file path).");
        }

        return SqliteConnectionBuilder.BuildConnectionString(ServerName);
    }

    private string BuildSqlServerConnectionString(string? initialCatalog)
    {
        var builder = new SqlConnectionStringBuilder
        {
            ApplicationName = "DatabaseProfiler.App",
            DataSource = ServerName,
            Encrypt = true,
            InitialCatalog = string.IsNullOrWhiteSpace(initialCatalog) ? "master" : initialCatalog,
            TrustServerCertificate = true
        };

        if (AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.IntegratedSecurity = false;
            builder.UserID = UserName;
            builder.Password = Password;
        }

        return builder.ConnectionString;
    }
}

public static class ConnectionSessionState
{
    private const string SessionKey = "DatabaseProfiler.ConnectionSession";
    private const string ActiveReportJobSessionKey = "DatabaseProfiler.ActiveReportJobId";

    public static ConnectionSessionModel? GetConnection(this ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var json = session.GetString(SessionKey);
        return string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<ConnectionSessionModel>(json);
    }

    public static void SetConnection(this ISession session, ConnectionSessionModel connection)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(connection);

        session.SetString(SessionKey, JsonSerializer.Serialize(connection));
    }

    public static string? GetActiveReportJobId(this ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return session.GetString(ActiveReportJobSessionKey);
    }

    public static string GetTableRowCountCacheKey(string serverName, string databaseName, string schemaName, string tableName)
    {
        return string.Join("|", serverName, databaseName, schemaName, tableName);
    }

    public static bool TryGetCachedTableRowCount(this ISession session, string databaseName, string schemaName, string tableName, out long rowCount)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection();
        if (connection is null)
        {
            rowCount = 0L;
            return false;
        }

        var key = GetTableRowCountCacheKey(connection.ServerName ?? string.Empty, databaseName, schemaName, tableName);
        return connection.TableRowCountCache.TryGetValue(key, out rowCount);
    }

    public static void SetCachedTableRowCount(this ISession session, string databaseName, string schemaName, string tableName, long rowCount)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection();
        if (connection is null)
        {
            return;
        }

        var key = GetTableRowCountCacheKey(connection.ServerName ?? string.Empty, databaseName, schemaName, tableName);
        connection.TableRowCountCache[key] = rowCount;
        session.SetConnection(connection);
    }

    public static void SetActiveReportJobId(this ISession session, string? jobId)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(jobId))
        {
            session.Remove(ActiveReportJobSessionKey);
            return;
        }

        session.SetString(ActiveReportJobSessionKey, jobId);
    }

    public static void ClearActiveReportJobId(this ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        session.Remove(ActiveReportJobSessionKey);
    }

    public static string? ResolveDatabaseName(this ISession session, string? postedDatabaseName)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (!string.IsNullOrWhiteSpace(postedDatabaseName))
        {
            return postedDatabaseName.Trim();
        }

        return session.GetConnection()?.SelectedDatabaseName;
    }

    public static string? ResolveDatabaseName(string? postedDatabaseName, string? sessionDatabaseName)
    {
        return !string.IsNullOrWhiteSpace(postedDatabaseName)
            ? postedDatabaseName.Trim()
            : string.IsNullOrWhiteSpace(sessionDatabaseName)
                ? null
                : sessionDatabaseName.Trim();
    }

    public static void SetDatabaseSelection(this ISession session, string? selectedDatabaseName)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        if (!string.Equals(connection.SelectedDatabaseName, selectedDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            connection.SelectedSchemaScope = null;
            connection.SchemaScopeIsInitialized = false;
        }

        connection.SelectedDatabaseName = selectedDatabaseName;
        connection.SelectedObjectKind = null;
        connection.SelectedObjectSchemaName = null;
        connection.SelectedObjectName = null;
        connection.SelectedColumnName = null;
        session.SetConnection(connection);
    }

    public static void SetSchemaScope(this ISession session, string? selectedSchemaScope)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(selectedSchemaScope))
        {
            var connection = session.GetConnection() ?? new ConnectionSessionModel();
            connection.SelectedSchemaScope = null;
            connection.SchemaScopeIsInitialized = true;
            session.SetConnection(connection);
            return;
        }

        session.SetSchemaScopes([selectedSchemaScope]);
    }

    public static void SetSchemaScopes(this ISession session, IEnumerable<string> selectedSchemaScopes)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedSchemaScopes);

        var selected = selectedSchemaScopes.ToArray();
        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        connection.SelectedSchemaScope = selected.Length == 0
            ? string.Empty
            : SchemaScopeCodec.EncodeCanonical(selected);
        connection.SchemaScopeIsInitialized = true;
        session.SetConnection(connection);
    }

    public static void SetSchemaScopes(
        this ISession session,
        IEnumerable<string> selectedSchemaScopes,
        IEnumerable<string> availableSchemaScopes)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedSchemaScopes);
        ArgumentNullException.ThrowIfNull(availableSchemaScopes);

        var selected = selectedSchemaScopes.ToArray();
        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        var encodedSelection = SchemaScopeCodec.EncodeCanonical(selected);
        connection.SelectedSchemaScope = selected.Length == 0
            ? string.Empty
            : SchemaScopeCodec.RepresentsAllSchemas(encodedSelection, availableSchemaScopes)
                ? null
                : encodedSelection;
        connection.SchemaScopeIsInitialized = true;
        session.SetConnection(connection);
    }

    public static IReadOnlyList<string> GetSchemaScopes(this ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var selectedScope = session.GetConnection()?.SelectedSchemaScope;
        return SchemaScopeCodec.DecodeCsv(selectedScope);
    }

    public static void SetReportTableSelection(this ISession session, IEnumerable<string> selectedTableValues, bool includeTableProfileInfo = true)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedTableValues);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        connection.SelectedReportTableValues = selectedTableValues
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        connection.IncludeTableProfileInfo = includeTableProfileInfo;
        session.SetConnection(connection);
    }

    public static void SetSelectedTableValues(this ISession session, string? selectedDatabaseName, IEnumerable<string> selectedTableValues)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selectedTableValues);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        var databaseName = string.IsNullOrWhiteSpace(selectedDatabaseName) ? "" : selectedDatabaseName.Trim();
        connection.SelectedTableValuesByDatabase ??= new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        connection.SelectedTableValuesByDatabase[databaseName] = selectedTableValues
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        session.SetConnection(connection);
    }

    public static IReadOnlyList<string> GetSelectedTableValues(this ISession session, string? selectedDatabaseName)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection();
        var databaseName = string.IsNullOrWhiteSpace(selectedDatabaseName) ? "" : selectedDatabaseName.Trim();
        if (connection?.SelectedTableValuesByDatabase is null
            || !connection.SelectedTableValuesByDatabase.TryGetValue(databaseName, out var values)
            || values is null)
        {
            return Array.Empty<string>();
        }

        return values;
    }

    public static void SetTableSelection(this ISession session, string? selectedDatabaseName, string? selectedTableSchemaName, string? selectedTableName)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        connection.SelectedDatabaseName = selectedDatabaseName;
        connection.SelectedObjectKind = "Table";
        connection.SelectedObjectSchemaName = selectedTableSchemaName;
        connection.SelectedObjectName = selectedTableName;
        connection.SelectedColumnName = null;
        session.SetConnection(connection);
    }

    public static void SetObjectSelection(this ISession session, string? selectedDatabaseName, string? selectedObjectKind, string? selectedObjectSchemaName, string? selectedObjectName)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        connection.SelectedDatabaseName = selectedDatabaseName;
        connection.SelectedObjectKind = selectedObjectKind;
        connection.SelectedObjectSchemaName = selectedObjectSchemaName;
        connection.SelectedObjectName = selectedObjectName;
        connection.SelectedColumnName = null;
        session.SetConnection(connection);
    }

    public static void SetColumnBrowserSort(this ISession session, string? sortColumn, bool sortDescending)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        connection.ColumnBrowserSortColumn = sortColumn;
        connection.ColumnBrowserSortDescending = sortDescending;
        session.SetConnection(connection);
    }

    public static void SetProfilingSort(this ISession session, string? sortColumn, bool sortDescending)
    {
        ArgumentNullException.ThrowIfNull(session);

        var connection = session.GetConnection() ?? new ConnectionSessionModel();
        connection.ProfilingSortColumn = sortColumn;
        connection.ProfilingSortDescending = sortDescending;
        session.SetConnection(connection);
    }
}
