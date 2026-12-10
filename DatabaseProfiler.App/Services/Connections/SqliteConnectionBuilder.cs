using Microsoft.Data.Sqlite;

namespace DatabaseProfiler.App.Services.Connections;

/// <summary>
/// SQLite connection string builder.
/// 
/// SQLite stores everything in a single file, so the "database" is the file path.
/// Unlike server-based providers, there is no separate ServerName/DatabaseName/Schema.
/// </summary>
public static class SqliteConnectionBuilder
{
    /// <summary>
    /// Builds a SQLite connection string from a file path.
    /// </summary>
    /// <param name="databaseFilePath">
    /// Full local path to an existing SQLite database file (e.g., C:\MyDatabases\blog.db).
    /// </param>
    /// <returns>SQLite connection string with file mode and cache settings</returns>
    /// <remarks>
    /// SQLite connection string features:
    /// - Mode=ReadWrite: Allows schema modifications (required for full features)
    /// - Cache=Shared: Allows multiple connections from same process
    /// - Timeout: Prevents hanging on locked databases (5 second default)
    /// 
    /// Example file path: C:\Users\Mark\Documents\blog.sqlite
    /// </remarks>
    public static string BuildConnectionString(string databaseFilePath)
    {
        if (string.IsNullOrWhiteSpace(databaseFilePath))
        {
            throw new ArgumentException("Database file path cannot be empty.", nameof(databaseFilePath));
        }

        if (!File.Exists(databaseFilePath))
        {
            throw new InvalidOperationException($"SQLite database file was not found. Please re-upload/select the file: {databaseFilePath}");
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFilePath,
            Mode = SqliteOpenMode.ReadWrite,        // Use existing file; do not silently create empty DBs
            Cache = SqliteCacheMode.Shared,         // Allow concurrent connections
            Pooling = false,                         // Avoid retaining file handles after profiling
            DefaultTimeout = 5                       // 5 second timeout
        };

        return builder.ConnectionString;
    }

    public static string GetDisplayFileName(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return string.Empty;
        }

        var fileName = Path.GetFileName(filePath);
        var separatorIndex = fileName.IndexOf('_');
        if (separatorIndex > 0)
        {
            var prefix = fileName[..separatorIndex];
            if (prefix.Length == 32 && prefix.All(Uri.IsHexDigit))
            {
                return fileName[(separatorIndex + 1)..];
            }
        }

        return fileName;
    }

    public static string GetDisplayDatabaseName(string? filePath)
    {
        return Path.GetFileNameWithoutExtension(GetDisplayFileName(filePath));
    }

    /// <summary>
    /// Builds a SQLite connection string for a database that already exists.
    /// 
    /// Throws if the file doesn't exist (strict mode).
    /// </summary>
    public static string BuildConnectionStringReadOnly(string databaseFilePath)
    {
        if (string.IsNullOrWhiteSpace(databaseFilePath))
        {
            throw new ArgumentException("Database file path cannot be empty.", nameof(databaseFilePath));
        }

        if (!File.Exists(databaseFilePath))
        {
            throw new FileNotFoundException($"SQLite database file not found: {databaseFilePath}", databaseFilePath);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFilePath,
            Mode = SqliteOpenMode.ReadOnly,         // Read-only mode
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
            DefaultTimeout = 5
        };

        return builder.ConnectionString;
    }
}
