using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Connections;

public class IndexModel : PageModel
{
    private readonly IDatabaseMetadataProviderResolver _providerResolver;
    private readonly IWebHostEnvironment _environment;

    public IndexModel(IDatabaseMetadataProviderResolver providerResolver, IWebHostEnvironment environment)
    {
        _providerResolver = providerResolver;
        _environment = environment;
    }

    [BindProperty]
    public ConnectionInputModel Input { get; set; } = new();

    [BindProperty]
    public IFormFile? AccessDatabaseFile { get; set; }

    [TempData]
    public string? ConnectedServerName { get; set; }

    [TempData]
    public string? ConnectionStatus { get; set; }

    public string? AccessSelectedFileName { get; private set; }

    public SelectList DatabaseProviders { get; private set; } = default!;

    public SelectList AuthenticationMethods { get; private set; } = default!;

    public void OnGet()
    {
        DatabaseProviders = CreateDatabaseProviders();
        AuthenticationMethods = CreateAuthenticationMethods();

        var existingConnection = HttpContext.Session.GetConnection();
        if (existingConnection is null)
        {
            return;
        }

        Input.ProviderType = existingConnection.ProviderType;
        Input.AuthenticationMethod = existingConnection.AuthenticationMethod;
        Input.ServerName = existingConnection.ServerName;
        Input.UserName = existingConnection.UserName;

        if (existingConnection.ProviderType == DatabaseProviderType.MicrosoftAccess)
        {
            AccessSelectedFileName = GetFriendlyAccessFileName(existingConnection.ServerName);
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        DatabaseProviders = CreateDatabaseProviders();
        AuthenticationMethods = CreateAuthenticationMethods();
        ConnectedServerName = Input.ServerName;

        string? uploadedAccessFilePath = null;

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

        if (string.IsNullOrWhiteSpace(Input.ServerName))
        {
            ModelState.AddModelError(nameof(Input.ServerName), "A server name is required.");
            return Page();
        }

        if ((Input.ProviderType == DatabaseProviderType.PostgreSql
             || Input.ProviderType == DatabaseProviderType.MySql
             || Input.ProviderType == DatabaseProviderType.IBMDb2)
            && Input.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough)
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(Input.ProviderType);
            ModelState.AddModelError(nameof(Input.AuthenticationMethod), $"{providerName} currently supports user name/password authentication only.");
            return Page();
        }

        if (Input.ProviderType == DatabaseProviderType.MicrosoftAccess
            && Input.AuthenticationMethod != AuthenticationMethod.WindowsTrustedPassThrough)
        {
            ModelState.AddModelError(nameof(Input.AuthenticationMethod), "Microsoft Access currently supports file-based connections without user name/password authentication.");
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
            TryDeleteUploadedAccessFile(uploadedAccessFilePath);
            ModelState.AddModelError(string.Empty, $"Could not connect: {ex.Message}");
            return Page();
        }
        catch (InvalidOperationException ex)
        {
            TryDeleteUploadedAccessFile(uploadedAccessFilePath);
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDeleteUploadedAccessFile(uploadedAccessFilePath);
            ModelState.AddModelError(string.Empty, "Connection attempt was canceled.");
            return Page();
        }

        HttpContext.Session.SetConnection(connection);

        ConnectionStatus = Input.AuthenticationMethod == AuthenticationMethod.WindowsTrustedPassThrough
            ? "Using Windows trusted pass-through. No separate database credentials are required if your Windows account already has access."
            : "Connection established for the current session.";

        return RedirectToPage("/Databases/Index");
    }

    private static SelectList CreateDatabaseProviders()
    {
        var providers = new[]
        {
            new SelectListItem("SQL Server", DatabaseProviderType.SqlServer.ToString()),
            new SelectListItem("PostgreSQL", DatabaseProviderType.PostgreSql.ToString()),
            new SelectListItem("MySQL", DatabaseProviderType.MySql.ToString()),
            new SelectListItem("IBM Db2", DatabaseProviderType.IBMDb2.ToString()),
            new SelectListItem("Microsoft Access (.mdb, .accdb)", DatabaseProviderType.MicrosoftAccess.ToString()),
            new SelectListItem("Oracle (coming soon)", DatabaseProviderType.Oracle.ToString()) { Disabled = true },
            new SelectListItem("SQLite (coming soon)", DatabaseProviderType.Sqlite.ToString()) { Disabled = true }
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

        var uploadDirectory = Path.Combine(_environment.ContentRootPath, "App_Data", "AccessUploads");
        Directory.CreateDirectory(uploadDirectory);

        var savedPath = Path.Combine(uploadDirectory, $"{Guid.NewGuid():N}_{fileName}");
        await using var targetStream = new FileStream(savedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await accessFile.CopyToAsync(targetStream, cancellationToken);

        return savedPath;
    }

    private static void TryDeleteUploadedAccessFile(string? uploadedFilePath)
    {
        if (string.IsNullOrWhiteSpace(uploadedFilePath))
        {
            return;
        }

        try
        {
            if (System.IO.File.Exists(uploadedFilePath))
            {
                System.IO.File.Delete(uploadedFilePath);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string? GetFriendlyAccessFileName(string? sourcePath)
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
