using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Connections;

public class IndexModel : PageModel
{
    private const string AnonymousSavedConnectionScopeCookie = "DatabaseProfiler.SavedConnections.Scope";

    private readonly IDatabaseMetadataProviderResolver _providerResolver;
    private readonly ISavedConnectionStore _savedConnectionStore;
    private readonly SessionUploadStore _sessionUploadStore;

    public IndexModel(
        IDatabaseMetadataProviderResolver providerResolver,
        ISavedConnectionStore savedConnectionStore,
        SessionUploadStore sessionUploadStore)
    {
        _providerResolver = providerResolver;
        _savedConnectionStore = savedConnectionStore;
        _sessionUploadStore = sessionUploadStore;
    }

    [BindProperty]
    public ConnectionInputModel Input { get; set; } = new();

    [BindProperty]
    public IFormFile? AccessDatabaseFile { get; set; }

    [BindProperty]
    public IFormFile? SqliteDatabaseFile { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedSavedConnectionId { get; set; }

    [BindProperty]
    public string? NewSavedConnectionName { get; set; }

    [BindProperty]
    public bool SaveAsNewConnection { get; set; }

    [TempData]
    public string? ConnectedServerName { get; set; }

    [TempData]
    public string? ConnectionStatus { get; set; }

    public string? AccessSelectedFileName { get; private set; }

    public string? SqliteSelectedFileName { get; private set; }

    public string? SavedConnectionStatusMessage { get; private set; }

    public SelectList DatabaseProviders { get; private set; } = default!;

    public SelectList SavedConnections { get; private set; } = default!;

    public SelectList AuthenticationMethods { get; private set; } = default!;

    public void OnGet()
    {
        var userScopeId = GetOrCreateSavedConnectionUserScopeId();

        DatabaseProviders = CreateDatabaseProviders();
        SavedConnections = CreateSavedConnectionsSelectList(userScopeId, SelectedSavedConnectionId);
        AuthenticationMethods = CreateAuthenticationMethods();

        if (!string.IsNullOrWhiteSpace(SelectedSavedConnectionId))
        {
            try
            {
                ApplySavedConnectionPayload(_savedConnectionStore.LoadPayload(userScopeId, SelectedSavedConnectionId));
            }
            catch (InvalidOperationException ex)
            {
                SavedConnectionStatusMessage = ex.Message;
                return;
            }
        }

        var existingConnection = HttpContext.Session.GetConnection();
        if (existingConnection is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedSavedConnectionId))
        {
            Input.ProviderType = existingConnection.ProviderType;
            Input.AuthenticationMethod = existingConnection.AuthenticationMethod;
            Input.ServerName = existingConnection.ServerName;
            Input.UserName = existingConnection.UserName;

            if (existingConnection.ProviderType == DatabaseProviderType.MicrosoftAccess)
            {
                AccessSelectedFileName = GetFriendlyAccessFileName(existingConnection.ServerName);
            }

            if (existingConnection.ProviderType == DatabaseProviderType.Sqlite)
            {
                SqliteSelectedFileName = GetFriendlySqliteFileName(existingConnection.ServerName);
            }
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var userScopeId = GetOrCreateSavedConnectionUserScopeId();

        DatabaseProviders = CreateDatabaseProviders();
        SavedConnections = CreateSavedConnectionsSelectList(userScopeId, SelectedSavedConnectionId);
        AuthenticationMethods = CreateAuthenticationMethods();

        if (!string.IsNullOrWhiteSpace(SelectedSavedConnectionId))
        {
            try
            {
                ApplySavedConnectionPayload(_savedConnectionStore.LoadPayload(userScopeId, SelectedSavedConnectionId));
            }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError(nameof(SelectedSavedConnectionId), ex.Message);
                return Page();
            }
        }

        ConnectedServerName = Input.ServerName;

        string? uploadedAccessFilePath = null;
        string? uploadedSqliteFilePath = null;

        if (Input.ProviderType == DatabaseProviderType.MicrosoftAccess)
        {
            if (AccessDatabaseFile is { Length: > 0 })
            {
                try
                {
                    uploadedAccessFilePath = await SaveUploadedAccessFileAsync(AccessDatabaseFile, cancellationToken);
                    Input.ServerName = uploadedAccessFilePath;
                    ConnectedServerName = AccessDatabaseFile.FileName;
                    AccessSelectedFileName = AccessDatabaseFile.FileName;
                }
                catch (InvalidOperationException ex)
                {
                    ModelState.AddModelError(nameof(Input.ServerName), ex.Message);
                    return Page();
                }
            }
            else if (!string.IsNullOrWhiteSpace(SelectedSavedConnectionId))
            {
                ModelState.AddModelError(nameof(Input.ServerName), "Saved Access profiles require selecting the database file with Browse for each new session.");
                return Page();
            }
            else if (string.IsNullOrWhiteSpace(Input.ServerName))
            {
                ModelState.AddModelError(nameof(Input.ServerName), "Select a Microsoft Access .mdb or .accdb file using Browse.");
                return Page();
            }
            else
            {
                AccessSelectedFileName = GetFriendlyAccessFileName(Input.ServerName);
            }
        }

        if (Input.ProviderType == DatabaseProviderType.Sqlite)
        {
            if (SqliteDatabaseFile is { Length: > 0 })
            {
                try
                {
                    uploadedSqliteFilePath = await SaveUploadedSqliteFileAsync(SqliteDatabaseFile, cancellationToken);
                    Input.ServerName = uploadedSqliteFilePath;
                    ConnectedServerName = SqliteDatabaseFile.FileName;
                    SqliteSelectedFileName = SqliteDatabaseFile.FileName;
                }
                catch (InvalidOperationException ex)
                {
                    ModelState.AddModelError(nameof(Input.ServerName), ex.Message);
                    return Page();
                }
            }
            else if (!string.IsNullOrWhiteSpace(SelectedSavedConnectionId))
            {
                ModelState.AddModelError(nameof(Input.ServerName), "Saved SQLite profiles require selecting the database file with Browse for each new session.");
                return Page();
            }
            else if (string.IsNullOrWhiteSpace(Input.ServerName))
            {
                ModelState.AddModelError(nameof(Input.ServerName), "Select a SQLite database file (.db, .sqlite, or .sqlite3) using Browse.");
                return Page();
            }
            else
            {
                SqliteSelectedFileName = GetFriendlySqliteFileName(Input.ServerName);
            }
        }

        if (Input.ProviderType == DatabaseProviderType.MicrosoftAccess && !string.IsNullOrWhiteSpace(Input.ServerName))
        {
            AccessSelectedFileName ??= GetFriendlyAccessFileName(Input.ServerName);
        }

        if (Input.ProviderType == DatabaseProviderType.Sqlite && !string.IsNullOrWhiteSpace(Input.ServerName))
        {
            SqliteSelectedFileName ??= GetFriendlySqliteFileName(Input.ServerName);
        }

        if (string.IsNullOrWhiteSpace(Input.ServerName))
        {
            ModelState.AddModelError(nameof(Input.ServerName), "A server name is required.");
            return Page();
        }

        if ((Input.ProviderType == DatabaseProviderType.PostgreSql
             || Input.ProviderType == DatabaseProviderType.Oracle
             || Input.ProviderType == DatabaseProviderType.MySql
             || Input.ProviderType == DatabaseProviderType.IBMDb2)
            && Input.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough)
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(Input.ProviderType);
            ModelState.AddModelError(nameof(Input.AuthenticationMethod), $"{providerName} currently supports user name/password authentication only.");
            return Page();
        }

        if ((Input.ProviderType == DatabaseProviderType.MicrosoftAccess
             || Input.ProviderType == DatabaseProviderType.Sqlite)
            && Input.AuthenticationMethod != AuthenticationMethod.WindowsTrustedPassThrough)
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(Input.ProviderType);
            ModelState.AddModelError(nameof(Input.AuthenticationMethod), $"{providerName} currently supports file-based connections without user name/password authentication.");
            return Page();
        }

        if (Input.AuthenticationMethod != AuthenticationMethod.WindowsTrustedPassThrough
            && (string.IsNullOrWhiteSpace(Input.UserName) || string.IsNullOrWhiteSpace(Input.Password)))
        {
            ModelState.AddModelError(nameof(Input.UserName), "A user name and password are required.");
            return Page();
        }

        var connection = new ConnectionSessionModel
        {
            AuthenticationMethod = Input.AuthenticationMethod,
            ProviderType = Input.ProviderType,
            Password = Input.Password,
            ServerName = Input.ServerName,
            UserName = Input.UserName
        };

        try
        {
            var provider = _providerResolver.Resolve(connection);
            await provider.CanConnectAsync(connection, cancellationToken);
        }
        catch (DatabaseMetadataProviderException ex)
        {
            _sessionUploadStore.Delete(uploadedAccessFilePath);
            _sessionUploadStore.Delete(uploadedSqliteFilePath);

            var providerMessage = ex.Message;
            if (Input.ProviderType == DatabaseProviderType.Oracle
                && ex.InnerException is not null
                && providerMessage.IndexOf("ORA-", StringComparison.OrdinalIgnoreCase) < 0)
            {
                providerMessage = $"{providerMessage} ({ex.InnerException.Message})";
            }

            ModelState.AddModelError(string.Empty, $"Could not connect: {providerMessage}");
            return Page();
        }
        catch (InvalidOperationException ex)
        {
            _sessionUploadStore.Delete(uploadedAccessFilePath);
            _sessionUploadStore.Delete(uploadedSqliteFilePath);
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _sessionUploadStore.Delete(uploadedAccessFilePath);
            _sessionUploadStore.Delete(uploadedSqliteFilePath);
            ModelState.AddModelError(string.Empty, "Connection attempt was canceled.");
            return Page();
        }

        HttpContext.Session.SetConnection(connection);
        _sessionUploadStore.KeepOnlyForSession(
            HttpContext.Session.Id,
            uploadedAccessFilePath ?? uploadedSqliteFilePath ?? connection.ServerName);

        var statusMessage = Input.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough
            ? "Using Windows trusted pass-through. No separate database credentials are required if your Windows account already has access."
            : "Connection established for the current session.";

        if (SaveAsNewConnection)
        {
            var payload = BuildSavedConnectionPayload(connection);
            var standardizedProfileName = BuildStandardSavedConnectionName(payload);

            try
            {
                _savedConnectionStore.SaveNewProfile(userScopeId, standardizedProfileName, payload);
                statusMessage += $" Saved connection '{standardizedProfileName}' was created.";
            }
            catch (InvalidOperationException ex)
            {
                statusMessage += $" Saved connection was not created: {ex.Message}";
            }
        }

        ConnectionStatus = statusMessage;
        return RedirectToPage("/Databases/Index");
    }

    public IActionResult OnPostDeleteSavedConnection()
    {
        var userScopeId = GetOrCreateSavedConnectionUserScopeId();

        DatabaseProviders = CreateDatabaseProviders();
        SavedConnections = CreateSavedConnectionsSelectList(userScopeId, SelectedSavedConnectionId);
        AuthenticationMethods = CreateAuthenticationMethods();

        if (string.IsNullOrWhiteSpace(SelectedSavedConnectionId))
        {
            SavedConnectionStatusMessage = "Select a saved connection before deleting.";
            return Page();
        }

        try
        {
            _savedConnectionStore.DeleteProfile(userScopeId, SelectedSavedConnectionId);
            SelectedSavedConnectionId = string.Empty;
            SavedConnectionStatusMessage = "Saved connection deleted.";
            SavedConnections = CreateSavedConnectionsSelectList(userScopeId, SelectedSavedConnectionId);
        }
        catch (InvalidOperationException ex)
        {
            SavedConnectionStatusMessage = ex.Message;
        }

        return Page();
    }

    private SelectList CreateSavedConnectionsSelectList(string userScopeId, string? selectedSavedConnectionId)
    {
        var items = new List<SelectListItem>
        {
            new("Manual entry (not saved)", string.Empty)
        };

        var profiles = _savedConnectionStore.ListProfiles(userScopeId);
        if (profiles.Count > 0)
        {
            items.Add(new SelectListItem("──────────", "__separator__")
            {
                Disabled = true
            });
        }

        foreach (var profile in profiles)
        {
            items.Add(new SelectListItem(profile.Name, profile.Id));
        }

        return new SelectList(items, "Value", "Text", selectedSavedConnectionId ?? string.Empty);
    }

    private string GetOrCreateSavedConnectionUserScopeId()
    {
        if (User.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(User.Identity.Name))
        {
            return $"auth:{User.Identity.Name}";
        }

        if (Request.Cookies.TryGetValue(AnonymousSavedConnectionScopeCookie, out var existingScopeId)
            && Guid.TryParse(existingScopeId, out _))
        {
            return $"anon:{existingScopeId}";
        }

        var generatedScopeId = Guid.NewGuid().ToString("N");
        Response.Cookies.Append(AnonymousSavedConnectionScopeCookie, generatedScopeId, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddYears(2)
        });

        return $"anon:{generatedScopeId}";
    }

    private void ApplySavedConnectionPayload(SavedConnectionPayload payload)
    {
        Input.ProviderType = payload.ProviderType;
        Input.AuthenticationMethod = payload.AuthenticationMethod;

        if (IsFileBasedProvider(payload.ProviderType))
        {
            Input.ServerName = string.Empty;
            if (payload.ProviderType == DatabaseProviderType.MicrosoftAccess)
            {
                AccessSelectedFileName = GetFriendlyAccessFileName(payload.ServerName);
            }
            else if (payload.ProviderType == DatabaseProviderType.Sqlite)
            {
                SqliteSelectedFileName = GetFriendlySqliteFileName(payload.ServerName);
            }
        }
        else
        {
            Input.ServerName = payload.ServerName;
        }

        Input.UserName = payload.UserName;
        Input.Password = payload.Password;
    }

    private static SavedConnectionPayload BuildSavedConnectionPayload(ConnectionSessionModel connection)
    {
        var providerType = connection.ProviderType;
        var serverName = IsFileBasedProvider(providerType)
            ? GetFriendlyFileName(connection.ServerName) ?? string.Empty
            : connection.ServerName ?? string.Empty;

        return new SavedConnectionPayload
        {
            ProviderType = providerType,
            AuthenticationMethod = connection.AuthenticationMethod,
            ServerName = serverName,
            UserName = connection.UserName,
            Password = connection.Password
        };
    }

    private static string BuildStandardSavedConnectionName(SavedConnectionPayload payload)
    {
        var providerPart = payload.ProviderType switch
        {
            DatabaseProviderType.SqlServer => "SQLServer",
            DatabaseProviderType.MicrosoftAccess => "MicrosoftAccess",
            DatabaseProviderType.Sqlite => "SQLite",
            _ => ToNamePart(DatabaseProviderCapabilities.GetDisplayName(payload.ProviderType), payload.ProviderType.ToString())
        };

        var serverPart = payload.ProviderType is DatabaseProviderType.MicrosoftAccess or DatabaseProviderType.Sqlite
            ? ToNamePart(GetFriendlyFileName(payload.ServerName), "LocalFile")
            : ToNamePart(payload.ServerName, "Server");

        var userPart = payload.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough
            ? "WindowsTrusted"
            : ToNamePart(payload.UserName, "DbUser");

        return $"{providerPart}-{serverPart}-{userPart}";
    }

    private static string ToNamePart(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var part = raw.Trim();
        foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
        {
            part = part.Replace(invalidCharacter, '-');
        }

        part = part.Replace(' ', '-');

        return string.IsNullOrWhiteSpace(part) ? fallback : part;
    }

    private static SelectList CreateDatabaseProviders()
    {
        var providers = new[]
        {
            new SelectListItem("IBM Db2", DatabaseProviderType.IBMDb2.ToString()),
            new SelectListItem("Microsoft Access (.mdb, .accdb)", DatabaseProviderType.MicrosoftAccess.ToString()),
            new SelectListItem("MySQL", DatabaseProviderType.MySql.ToString()),
            new SelectListItem("Oracle", DatabaseProviderType.Oracle.ToString()),
            new SelectListItem("PostgreSQL", DatabaseProviderType.PostgreSql.ToString()),
            new SelectListItem("SQL Server", DatabaseProviderType.SqlServer.ToString()),
            new SelectListItem("SQLite (.db, .sqlite, .sqlite3)", DatabaseProviderType.Sqlite.ToString())
        };

        return new SelectList(providers, "Value", "Text", DatabaseProviderType.SqlServer.ToString());
    }

    private async Task<string> SaveUploadedAccessFileAsync(IFormFile accessFile, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(accessFile.FileName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidOperationException("Select a valid Microsoft Access .mdb or .accdb file.");
        }

        var extension = Path.GetExtension(fileName);
        if (!string.Equals(extension, ".mdb", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".accdb", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Microsoft Access file uploads must end in .mdb or .accdb.");
        }

        return await _sessionUploadStore.SaveAsync(
            HttpContext.Session.Id,
            accessFile,
            "AccessUploads",
            cancellationToken);
    }

    private async Task<string> SaveUploadedSqliteFileAsync(IFormFile sqliteFile, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(sqliteFile.FileName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidOperationException("Select a valid SQLite .db, .sqlite, or .sqlite3 file.");
        }

        var extension = Path.GetExtension(fileName);
        if (!string.Equals(extension, ".db", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".sqlite", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".sqlite3", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("SQLite file uploads must end in .db, .sqlite, or .sqlite3.");
        }

        return await _sessionUploadStore.SaveAsync(
            HttpContext.Session.Id,
            sqliteFile,
            "SqliteUploads",
            cancellationToken);
    }

    private static string? GetFriendlyAccessFileName(string? sourcePath)
    {
        return GetFriendlyFileName(sourcePath);
    }

    private static string? GetFriendlySqliteFileName(string? sourcePath)
    {
        var fileName = SqliteConnectionBuilder.GetDisplayFileName(sourcePath);
        return string.IsNullOrWhiteSpace(fileName) ? null : fileName;
    }

    private static string? GetFriendlyFileName(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return null;
        }

        var fileName = Path.GetFileName(sourcePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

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

    private static bool IsFileBasedProvider(DatabaseProviderType providerType)
    {
        return providerType is DatabaseProviderType.MicrosoftAccess or DatabaseProviderType.Sqlite;
    }

    private static SelectList CreateAuthenticationMethods()
    {
        var methods = new[]
        {
            new SelectListItem("User name/password authentication", AuthenticationMethod.SqlServer.ToString()),
            new SelectListItem("Windows trusted authentication pass-through", AuthenticationMethod.WindowsTrustedPassThrough.ToString())
        };

        return new SelectList(methods, "Value", "Text", AuthenticationMethod.WindowsTrustedPassThrough.ToString());
    }
}
