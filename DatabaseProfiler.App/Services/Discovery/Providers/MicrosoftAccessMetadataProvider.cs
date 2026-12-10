using System.Data.OleDb;
using System.Runtime.Versioning;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

[SupportedOSPlatform("windows")]
public sealed class MicrosoftAccessMetadataProvider : IDatabaseMetadataProvider
{
    private static readonly string[] AceProviderNames =
    [
        "Microsoft.ACE.OLEDB.16.0",
        "Microsoft.ACE.OLEDB.12.0"
    ];

    public DatabaseProviderType ProviderType => DatabaseProviderType.MicrosoftAccess;

    public async Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (!OperatingSystem.IsWindows())
        {
            throw new DatabaseMetadataProviderException(
                "Microsoft Access connections require Windows and a compatible ACE OLE DB provider.",
                new PlatformNotSupportedException("Microsoft Access is supported on Windows only."));
        }

        if (connection.AuthenticationMethod != AuthenticationMethod.WindowsTrustedPassThrough)
        {
            throw new InvalidOperationException("Microsoft Access currently supports file-based connections without user name/password authentication.");
        }

        await using var sqlConnection = await OpenConnectionAsync(connection, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await CanConnectAsync(connection, cancellationToken);
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(ResolveAccessFilePath(connection.ServerName));
        var databaseName = NormalizeDatabaseName(fileNameWithoutExtension);
        return [databaseName];
    }

    public async Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = await OpenConnectionAsync(connection, cancellationToken);
            return await MicrosoftAccessTableAndColumnDiscovery.LoadTablesAsync(sqlConnection, cancellationToken);
        }
        catch (OleDbException ex)
        {
            throw new DatabaseMetadataProviderException($"Table discovery failed: {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException($"Table discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = await OpenConnectionAsync(connection, cancellationToken);
            return MicrosoftAccessTableAndColumnDiscovery.LoadColumns(sqlConnection, tableName);
        }
        catch (OleDbException ex)
        {
            throw new DatabaseMetadataProviderException($"Column discovery failed for '{tableName}': {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException($"Column discovery failed for '{tableName}': {ex.Message}", ex);
        }
    }

    public async Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = await OpenConnectionAsync(connection, cancellationToken);
            var tables = await MicrosoftAccessTableAndColumnDiscovery.LoadTablesAsync(sqlConnection, cancellationToken);
            var accessObjects = MicrosoftAccessObjectAndScriptDiscovery.DiscoverObjects(sqlConnection);

            return new SchemaBrowserViewModel
            {
                ServerName = connection.ServerName,
                DatabaseName = databaseName,
                TableCount = tables.Count,
                Tables = tables,
                ViewCount = accessObjects.Queries.Count,
                Views = accessObjects.Queries,
                FunctionCount = accessObjects.Macros.Count,
                Functions = accessObjects.Macros,
                StoredProcedureCount = accessObjects.Modules.Count,
                StoredProcedures = accessObjects.Modules,
                UserDefinedTypes = [],
                AccessForms = accessObjects.Forms,
                AccessReports = accessObjects.Reports
            };
        }
        catch (OleDbException ex)
        {
            throw new DatabaseMetadataProviderException($"Object discovery failed: {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException($"Object discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = await OpenConnectionAsync(connection, cancellationToken);
            return await MicrosoftAccessObjectAndScriptDiscovery.DiscoverObjectScriptAsync(sqlConnection, objectKind, objectName, cancellationToken);
        }
        catch (OleDbException ex)
        {
            throw new DatabaseMetadataProviderException($"Script discovery failed for '{objectName}': {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException($"Script discovery failed for '{objectName}': {ex.Message}", ex);
        }
    }

    public async Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var sqlConnection = await OpenConnectionAsync(connection, cancellationToken);
            return MicrosoftAccessRelationshipDiscovery.DiscoverRelationships(sqlConnection);
        }
        catch (OleDbException ex)
        {
            throw new DatabaseMetadataProviderException($"Relationship discovery failed: {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException($"Relationship discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await MicrosoftAccessConstraintDiscovery.DiscoverConstraintsAsync(connection, databaseName, cancellationToken);
        }
        catch (OleDbException ex)
        {
            throw new DatabaseMetadataProviderException($"Constraint discovery failed: {ex.Message}", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException($"Constraint discovery failed: {ex.Message}", ex);
        }
    }

    public async Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        try
        {
            // Phase 2: Implement trigger discovery
            return [];
        }
        catch (InvalidOperationException ex)
        {
            throw new DatabaseMetadataProviderException("Trigger discovery failed.", ex);
        }
    }

    [SupportedOSPlatform("windows")]
    internal static async Task<OleDbConnection> OpenConnectionAsync(
        ConnectionSessionModel connection,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new DatabaseMetadataProviderException(
                "Microsoft Access connections require Windows and a compatible ACE OLE DB provider.",
                new PlatformNotSupportedException("Microsoft Access is supported on Windows only."));
        }

        if (connection.AuthenticationMethod != AuthenticationMethod.WindowsTrustedPassThrough)
        {
            throw new InvalidOperationException("Microsoft Access currently supports file-based connections without user name/password authentication.");
        }

        var accessFilePath = ResolveAccessFilePath(connection.ServerName);

        foreach (var providerName in AceProviderNames)
        {
            var sqlConnection = new OleDbConnection(BuildConnectionString(providerName, accessFilePath));
            try
            {
                await sqlConnection.OpenAsync(cancellationToken);
                return sqlConnection;
            }
            catch (OleDbException ex) when (IsProviderRegistrationError(ex.Message))
            {
                await sqlConnection.DisposeAsync();
            }
            catch (InvalidOperationException ex) when (IsProviderRegistrationError(ex.Message))
            {
                await sqlConnection.DisposeAsync();
            }
            catch (Exception)
            {
                await sqlConnection.DisposeAsync();
                throw;
            }
        }

        throw new DatabaseMetadataProviderException(
            "Microsoft Access Database Engine (ACE) provider was not found or does not match the application's bitness. Install Microsoft Access Database Engine 2016 Redistributable (x64) and retry.",
            new NotSupportedException("ACE OLE DB provider is unavailable."));
    }

    private static string BuildConnectionString(string providerName, string filePath)
    {
        var builder = new OleDbConnectionStringBuilder
        {
            Provider = providerName,
            DataSource = filePath,
            PersistSecurityInfo = false
        };

        builder["Mode"] = "Read";

        return builder.ConnectionString;
    }

    private static string ResolveAccessFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new InvalidOperationException("A Microsoft Access file path is required before connecting.");
        }

        var normalizedPath = filePath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            throw new InvalidOperationException("A Microsoft Access file path is required before connecting.");
        }

        if (!IsUncOrDriveLetterPath(normalizedPath))
        {
            throw new InvalidOperationException("Microsoft Access paths must be UNC (\\\\server\\share\\file.accdb) or drive-letter based (C:\\folder\\file.accdb).");
        }

        var extension = Path.GetExtension(normalizedPath);
        if (!string.Equals(extension, ".accdb", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".mdb", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Microsoft Access file paths must end in .accdb or .mdb.");
        }

        var fullPath = Path.GetFullPath(normalizedPath);
        if (!System.IO.File.Exists(fullPath))
        {
            throw new InvalidOperationException($"Microsoft Access file was not found: {fullPath}");
        }

        return fullPath;
    }

    private static bool IsUncOrDriveLetterPath(string path)
    {
        if (path.StartsWith("\\\\", StringComparison.Ordinal))
        {
            return true;
        }

        return path.Length >= 3
               && char.IsLetter(path[0])
               && path[1] == ':'
               && (path[2] == '\\' || path[2] == '/');
    }

    private static bool IsProviderRegistrationError(string message)
    {
        return message.Contains("provider is not registered", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Class not registered", StringComparison.OrdinalIgnoreCase)
               || message.Contains("cannot be found", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeDatabaseName(string fileNameWithoutExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
        {
            return fileNameWithoutExtension;
        }

        var separatorIndex = fileNameWithoutExtension.IndexOf('_');
        if (separatorIndex > 0)
        {
            var prefix = fileNameWithoutExtension[..separatorIndex];
            if (prefix.Length == 32 && prefix.All(Uri.IsHexDigit))
            {
                return fileNameWithoutExtension[(separatorIndex + 1)..];
            }
        }

        return fileNameWithoutExtension;
    }
}
