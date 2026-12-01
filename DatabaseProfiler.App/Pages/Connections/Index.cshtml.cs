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

    public IndexModel(IDatabaseMetadataProviderResolver providerResolver)
    {
        _providerResolver = providerResolver;
    }

    [BindProperty]
    public ConnectionInputModel Input { get; set; } = new();

    [TempData]
    public string? ConnectedServerName { get; set; }

    [TempData]
    public string? ConnectionStatus { get; set; }

    public SelectList DatabaseProviders { get; private set; } = default!;

    public SelectList AuthenticationMethods { get; private set; } = default!;

    public void OnGet()
    {
        DatabaseProviders = CreateDatabaseProviders();
        AuthenticationMethods = CreateAuthenticationMethods();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        DatabaseProviders = CreateDatabaseProviders();
        AuthenticationMethods = CreateAuthenticationMethods();
        ConnectedServerName = Input.ServerName;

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
            ModelState.AddModelError(string.Empty, $"Could not connect: {ex.Message}");
            return Page();
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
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
            new SelectListItem("Oracle (coming soon)", DatabaseProviderType.Oracle.ToString()) { Disabled = true },
            new SelectListItem("SQLite (coming soon)", DatabaseProviderType.Sqlite.ToString()) { Disabled = true },
            new SelectListItem("Microsoft Access (.mdb, .accdb) (coming soon)", DatabaseProviderType.MicrosoftAccess.ToString()) { Disabled = true }
        };

        return new SelectList(providers, "Value", "Text", DatabaseProviderType.SqlServer.ToString());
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
