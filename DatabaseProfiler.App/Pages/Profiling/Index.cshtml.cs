using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Profiling;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Profiling;

public class IndexModel : PageModel
{
    private readonly TableProfilingService _tableProfilingService;

    public IndexModel(TableProfilingService tableProfilingService)
    {
        _tableProfilingService = tableProfilingService;
    }

    [BindProperty(SupportsGet = true)]
    public string? SelectedDatabaseName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedTableSchemaName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedTableName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedSchemaScope { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SortColumn { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool? SortDescending { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SelectedTableSelectionValue { get; set; }

    public ProfilingViewModel ViewModel { get; private set; } = new();

    public SelectList TableNames { get; private set; } = default!;

    public string? StatusMessage { get; private set; }

    private static readonly StringComparer SortComparer = StringComparer.OrdinalIgnoreCase;

    private static readonly string[] SortableColumns = ["Ordinal", "Name"];

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        var redirect = GetPrerequisiteRedirect();
        if (redirect is not null)
        {
            return redirect;
        }

        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var redirect = GetPrerequisiteRedirect();
        if (redirect is not null)
        {
            return redirect;
        }

        await LoadPageModelAsync(cancellationToken);
        return Page();
    }

    private IActionResult? GetPrerequisiteRedirect()
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            return RedirectToPage("/Connections/Index");
        }

        var databaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            return RedirectToPage("/Databases/Index");
        }

        return null;
    }

    private async Task LoadPageModelAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(connection.ServerName))
        {
            ViewModel = new ProfilingViewModel();
            TableNames = new SelectList(Array.Empty<string>());
            StatusMessage = "Connect to a database server first.";
            return;
        }

        if (!DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Profiling))
        {
            ViewModel = new ProfilingViewModel();
            TableNames = new SelectList(Array.Empty<string>());
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} profiling is not available in this release yet.";
            return;
        }

        var isOracleProvider = connection.ProviderType == DatabaseProviderType.Oracle;

        SelectedDatabaseName = HttpContext.Session.ResolveDatabaseName(SelectedDatabaseName);
        if (DatabaseProviderCapabilities.SupportsObjectSchemas(connection.ProviderType))
        {
            SelectedSchemaScope ??= connection.SelectedSchemaScope;
        }
        else
        {
            SelectedSchemaScope = null;
        }

        SortColumn = NormalizeSortColumn(SortColumn ?? connection.ProfilingSortColumn);
        SortDescending ??= connection.ProfilingSortDescending;

        if (string.IsNullOrWhiteSpace(SelectedTableSelectionValue)
            && string.IsNullOrWhiteSpace(SelectedTableSchemaName)
            && string.IsNullOrWhiteSpace(SelectedTableName)
            && string.Equals(connection.SelectedObjectKind, "Table", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(connection.SelectedObjectSchemaName)
            && !string.IsNullOrWhiteSpace(connection.SelectedObjectName))
        {
            SelectedTableSchemaName = connection.SelectedObjectSchemaName;
            SelectedTableName = connection.SelectedObjectName;
        }

        ApplySelectedTableSelection();

        if (string.IsNullOrWhiteSpace(SelectedDatabaseName))
        {
            ViewModel = new ProfilingViewModel();
            TableNames = new SelectList(Array.Empty<string>());
            StatusMessage = "Select a database to continue.";
            return;
        }

        try
        {
            var discovery = await _tableProfilingService.ProfileTableAsync(
                connection,
                SelectedDatabaseName,
                SelectedTableSchemaName,
                SelectedTableName,
                cancellationToken);

            ViewModel = discovery;
            SelectedTableSelectionValue = ViewModel.SelectedTableSelectionValue;
            SelectedTableSchemaName = ViewModel.SelectedTableSchemaName;
            SelectedTableName = ViewModel.SelectedTableName;
            ViewModel.ProfileScope = discovery.ProfileScope;
            TableNames = new SelectList(ViewModel.Tables, nameof(SchemaTableModel.SelectionValue), nameof(SchemaTableModel.DisplayName), SelectedTableSelectionValue);
            HttpContext.Session.SetTableSelection(SelectedDatabaseName, SelectedTableSchemaName, SelectedTableName);

            ViewModel.Columns = SortColumns(ViewModel.Columns, SortColumn, SortDescending.GetValueOrDefault());
            HttpContext.Session.SetProfilingSort(SortColumn, SortDescending.GetValueOrDefault());

            if (isOracleProvider && ViewModel.Columns.Count == 0)
            {
                StatusMessage = "No profiling data was returned for the selected table. The connected account may not have visibility to its columns.";
            }
            else if (isOracleProvider && ViewModel.Columns.Count > 0 && ViewModel.Columns.All(column => !column.RowsProfiled.HasValue))
            {
                var firstProfileNote = ViewModel.Columns
                    .Select(column => column.ProfileNote)
                    .FirstOrDefault(note => !string.IsNullOrWhiteSpace(note));
                StatusMessage = string.IsNullOrWhiteSpace(firstProfileNote)
                    ? "Oracle returned table columns but no profile metrics. Verify SELECT privileges on the selected table."
                    : firstProfileNote;
            }
            else
            {
                StatusMessage = null;
            }
        }
        catch (InvalidOperationException ex)
        {
            ViewModel = new ProfilingViewModel();
            TableNames = new SelectList(Array.Empty<string>());
            StatusMessage = ex.Message;
        }
    }

    public bool IsActiveSortColumn(string columnName)
    {
        return string.Equals(SortColumn, columnName, StringComparison.OrdinalIgnoreCase);
    }

    public bool GetNextSortDescending(string columnName)
    {
        return IsActiveSortColumn(columnName)
            ? !SortDescending.GetValueOrDefault()
            : false;
    }

    public string GetSortIndicator(string columnName)
    {
        if (!IsActiveSortColumn(columnName))
        {
            return string.Empty;
        }

        return SortDescending.GetValueOrDefault() ? "▼" : "▲";
    }

    private void ApplySelectedTableSelection()
    {
        if (!string.IsNullOrWhiteSpace(SelectedTableSelectionValue))
        {
            var parts = SelectedTableSelectionValue.Split('|', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2)
            {
                SelectedTableSchemaName = parts[0];
                SelectedTableName = parts[1];
                return;
            }

            if (parts.Length == 1)
            {
                SelectedTableSchemaName = string.Empty;
                SelectedTableName = parts[0];
                return;
            }
        }

        if (!string.IsNullOrWhiteSpace(SelectedTableName))
        {
            SelectedTableSelectionValue = string.IsNullOrWhiteSpace(SelectedTableSchemaName)
                ? SelectedTableName
                : $"{SelectedTableSchemaName}|{SelectedTableName}";
        }
    }

    private static string NormalizeSortColumn(string? sortColumn)
    {
        if (string.IsNullOrWhiteSpace(sortColumn))
        {
            return "Name";
        }

        return SortableColumns.Any(column => SortComparer.Equals(column, sortColumn))
            ? sortColumn
            : "Name";
    }

    private static IReadOnlyList<ColumnProfileModel> SortColumns(IReadOnlyList<ColumnProfileModel> columns, string? sortColumn, bool sortDescending)
    {
        return (sortColumn ?? "Name").ToLowerInvariant() switch
        {
            "ordinal" => sortDescending
                ? columns.OrderByDescending(column => column.Ordinal).ThenBy(column => column.Name, SortComparer).ToList()
                : columns.OrderBy(column => column.Ordinal).ThenBy(column => column.Name, SortComparer).ToList(),
            _ => sortDescending
                ? columns.OrderByDescending(column => column.Name, SortComparer).ThenBy(column => column.Ordinal).ToList()
                : columns.OrderBy(column => column.Name, SortComparer).ThenBy(column => column.Ordinal).ToList()
        };
    }
}