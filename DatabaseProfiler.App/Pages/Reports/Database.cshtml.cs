using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Models.Reporting;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery;
using DatabaseProfiler.App.Services.Reporting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Reports;

public class DatabaseModel : PageModel
{
    private readonly TableReportJobStore _jobStore;
    private readonly ITableReportJobQueue _jobQueue;
    private readonly SchemaDiscoveryService _schemaDiscoveryService;

    public DatabaseModel(ITableReportJobQueue jobQueue, TableReportJobStore jobStore, SchemaDiscoveryService schemaDiscoveryService)
    {
        _jobQueue = jobQueue;
        _jobStore = jobStore;
        _schemaDiscoveryService = schemaDiscoveryService;
    }

    public string? DatabaseName { get; private set; }

    public TableReportEstimateModel? Estimate { get; private set; }

    public string? ReportJobId { get; private set; }

    public TableReportProgressModel? ReportProgress { get; private set; }

    public string? ServerName { get; private set; }

    public string? StatusMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? jobId)
    {
        await LoadSelectionAsync();
        ReportJobId = ResolveJobId(jobId);
        Estimate = CreateEstimate();

        if (!string.IsNullOrWhiteSpace(ReportJobId))
        {
            ReportProgress = _jobStore.GetProgress(ReportJobId);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostGenerateAsync(CancellationToken cancellationToken)
    {
        await LoadSelectionAsync();

        if (!string.IsNullOrWhiteSpace(StatusMessage) || string.IsNullOrWhiteSpace(ServerName) || string.IsNullOrWhiteSpace(DatabaseName))
        {
            return Page();
        }

        var connection = HttpContext.Session.GetConnection();
        if (connection is null)
        {
            return Page();
        }

        var selectedValues = await GetAllTableValuesAsync(cancellationToken);
        if (selectedValues.Count == 0)
        {
            StatusMessage = "No tables were found in the selected database.";
            return Page();
        }

        const bool includeTableProfileInfo = false;
        const bool includeTableDetailSheets = false;
        var estimate = CreateEstimate(selectedValues.Count);
        if (estimate is null)
        {
            return Page();
        }

        var estimatedDurationSeconds = estimate.MaximumSeconds;
        var jobId = _jobStore.CreateJob(estimatedDurationSeconds, connection, DatabaseName!, selectedValues, includeTableDetailSheets);
        HttpContext.Session.SetActiveReportJobId(jobId);

        await _jobQueue.QueueAsync(new TableReportJobRequest(jobId, connection, DatabaseName!, selectedValues, estimatedDurationSeconds, includeTableProfileInfo, includeTableDetailSheets), CancellationToken.None);
        return RedirectToPage(new { jobId });
    }

    public IActionResult OnGetStatus(string? jobId)
    {
        var resolvedJobId = ResolveJobId(jobId);
        if (string.IsNullOrWhiteSpace(resolvedJobId))
        {
            return NotFound();
        }

        var progress = _jobStore.GetProgress(resolvedJobId);
        return progress is null ? NotFound() : new JsonResult(progress);
    }

    public IActionResult OnGetDownload(string? jobId)
    {
        var resolvedJobId = ResolveJobId(jobId);
        if (string.IsNullOrWhiteSpace(resolvedJobId))
        {
            return NotFound();
        }

        var report = _jobStore.GetResult(resolvedJobId);
        if (report is null)
        {
            var progress = _jobStore.GetProgress(resolvedJobId);
            if (progress?.IsFailed == true)
            {
                return BadRequest(progress.Message ?? "Report generation failed.");
            }

            return StatusCode(StatusCodes.Status409Conflict, "The report is not ready yet.");
        }

        HttpContext.Session.ClearActiveReportJobId();

        var connection = HttpContext.Session.GetConnection();
        var fileName = connection?.ProviderType == DatabaseProviderType.MicrosoftAccess
            ? CreateAccessDownloadName(connection.SelectedDatabaseName ?? DatabaseName, "DatabaseReport")
            : report.FileName;

        return File(report.Content, report.ContentType, fileName);
    }

    private async Task LoadSelectionAsync()
    {
        var connection = HttpContext.Session.GetConnection();
        ServerName = connection?.ServerName;
        DatabaseName = connection?.SelectedDatabaseName;

        if (string.IsNullOrWhiteSpace(ServerName) || string.IsNullOrWhiteSpace(DatabaseName))
        {
            StatusMessage = "Connect to a database server and choose a database first.";
            await Task.CompletedTask;
            return;
        }

        if (connection is not null && !DatabaseProviderCapabilities.Supports(connection.ProviderType, DatabaseFeature.Reporting))
        {
            var providerName = DatabaseProviderCapabilities.GetDisplayName(connection.ProviderType);
            StatusMessage = $"{providerName} database reporting is not available in this release yet.";
            await Task.CompletedTask;
            return;
        }

        StatusMessage = null;
        await Task.CompletedTask;
    }

    private TableReportEstimateModel? CreateEstimate(int? tableCount = null)
    {
        if (string.IsNullOrWhiteSpace(DatabaseName))
        {
            return null;
        }

        var count = tableCount ?? 1;
        var minimumSeconds = Math.Max(10, count * 3);
        var maximumSeconds = Math.Max(minimumSeconds, minimumSeconds + Math.Max(5, count));
        return new TableReportEstimateModel(count, minimumSeconds, maximumSeconds);
    }

    private string? ResolveJobId(string? jobId)
    {
        if (!string.IsNullOrWhiteSpace(jobId))
        {
            return jobId;
        }

        return HttpContext.Session.GetActiveReportJobId();
    }

    private static string CreateAccessDownloadName(string? databaseName, string reportKind)
    {
        var safeDatabaseName = string.IsNullOrWhiteSpace(databaseName) ? "Database" : databaseName.Trim();
        foreach (var invalidCharacter in System.IO.Path.GetInvalidFileNameChars())
        {
            safeDatabaseName = safeDatabaseName.Replace(invalidCharacter, '_');
        }

        if (string.IsNullOrWhiteSpace(safeDatabaseName))
        {
            safeDatabaseName = "Database";
        }

        if (safeDatabaseName.Length > 80)
        {
            safeDatabaseName = safeDatabaseName[..80];
        }

        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        return $"{safeDatabaseName}_{reportKind}_{timestamp}.xlsx";
    }

    private async Task<IReadOnlyCollection<string>> GetAllTableValuesAsync(CancellationToken cancellationToken)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null || string.IsNullOrWhiteSpace(DatabaseName))
        {
            return Array.Empty<string>();
        }

        try
        {
            var discovered = await _schemaDiscoveryService.DiscoverObjectBrowserAsync(connection, DatabaseName!, cancellationToken);
            return discovered.Tables.Select(table => table.SelectionValue).ToArray();
        }
        catch (InvalidOperationException)
        {
            return Array.Empty<string>();
        }
    }
}
