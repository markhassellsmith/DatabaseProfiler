using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Databases;

public class IndexModel : PageModel
{
    private readonly IDatabaseMetadataProviderResolver _providerResolver;

    public IndexModel(IDatabaseMetadataProviderResolver providerResolver)
    {
        _providerResolver = providerResolver;
    }

    [BindProperty]
    public string? SelectedDatabaseName { get; set; }

    [TempData]
    public string? ConnectedServerName { get; set; }

    [TempData]
    public string? ConnectionStatus { get; set; }

    public SelectList DatabaseNames { get; private set; } = default!;

    public string StatusMessage { get; private set; } = "Ready to load databases.";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadDatabasesAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadDatabasesAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            StatusMessage = "Select a database to continue.";
            return Page();
        }

        var connection = HttpContext.Session.GetConnection();
        if (connection is not null)
        {
            HttpContext.Session.SetDatabaseSelection(SelectedDatabaseName);
        }

        return RedirectToPage("/ObjectBrowser/Index", new { selectedDatabaseName = SelectedDatabaseName });
    }

    private async Task LoadDatabasesAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.DatabaseListing))
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} database listing is not available in this release yet.";
            return;
        }

        ConnectedServerName = connection.ServerName;

        try
        {
            var provider = _providerResolver.Resolve(connection);
            await provider.CanConnectAsync(connection, cancellationToken);
            var databaseNames = await provider.ListDatabasesAsync(connection, cancellationToken);

            DatabaseNames = new SelectList(databaseNames);
            StatusMessage = databaseNames.Count == 0
                ? $"No databases were returned from {connection.ServerName}."
                : $"Found {databaseNames.Count} databases from {connection.ServerName}.";
        }
        catch (DatabaseMetadataProviderException ex)
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = $"Could not load databases from {connection.ServerName}: {ex.Message}";
        }
        catch (InvalidOperationException ex)
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = ex.Message;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            DatabaseNames = new SelectList(Array.Empty<string>());
            StatusMessage = "Database loading was canceled.";
        }
    }
}
