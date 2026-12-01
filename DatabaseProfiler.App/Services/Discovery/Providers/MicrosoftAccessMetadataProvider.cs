using System.Data.OleDb;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;

namespace DatabaseProfiler.App.Services.Discovery.Providers;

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

        var accessFilePath = ResolveAccessFilePath(connection.ServerName);

        foreach (var providerName in AceProviderNames)
        {
            try
            {
                await using var sqlConnection = new OleDbConnection(BuildConnectionString(providerName, accessFilePath));
                await sqlConnection.OpenAsync(cancellationToken);
                return;
            }
            catch (OleDbException ex) when (IsProviderRegistrationError(ex.Message))
            {
                // Try another ACE provider version before failing.
            }
            catch (OleDbException ex)
            {
                throw new DatabaseMetadataProviderException($"Connection validation failed: {ex.Message}", ex);
            }
            catch (InvalidOperationException ex) when (IsProviderRegistrationError(ex.Message))
            {
                // Try another ACE provider version before failing.
            }
            catch (InvalidOperationException ex)
            {
                throw new DatabaseMetadataProviderException($"Connection validation failed: {ex.Message}", ex);
            }
        }

        throw new DatabaseMetadataProviderException(
            "Microsoft Access Database Engine (ACE) provider was not found or does not match the application's bitness. Install Microsoft Access Database Engine 2016 Redistributable (x64) and retry.",
            new NotSupportedException("ACE OLE DB provider is unavailable."));
    }

    public async Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await CanConnectAsync(connection, cancellationToken);
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(ResolveAccessFilePath(connection.ServerName));
        var databaseName = NormalizeDatabaseName(fileNameWithoutExtension);
        return [databaseName];
    }

    public Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<string?> DiscoverObjectScriptAsync(
        ConnectionSessionModel connection,
        string databaseName,
        string objectKind,
        string objectSchemaName,
        string objectName,
        CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    public Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
    {
        throw CreateNotAvailableException();
    }

    private static DatabaseMetadataProviderException CreateNotAvailableException()
    {
        return new DatabaseMetadataProviderException(
            "Microsoft Access schema/object discovery is not available in this release yet. Connection validation is available.",
            new NotSupportedException("Microsoft Access discovery is not yet implemented."));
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
