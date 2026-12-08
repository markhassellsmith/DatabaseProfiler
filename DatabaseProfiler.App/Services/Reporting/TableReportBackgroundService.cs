using DatabaseProfiler.App.Models.Reporting;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Services.Reporting;

public sealed class TableReportBackgroundService : BackgroundService
{
    private readonly ITableReportJobQueue _jobQueue;
    private readonly TableReportJobStore _jobStore;
    private readonly TableReportService _tableReportService;
    private readonly ExportRobustnessOptions _exportOptions;

    public TableReportBackgroundService(
        ITableReportJobQueue jobQueue,
        TableReportJobStore jobStore,
        TableReportService tableReportService,
        IOptions<ExportRobustnessOptions> exportOptions)
    {
        _jobQueue = jobQueue;
        _jobStore = jobStore;
        _tableReportService = tableReportService;
        _exportOptions = exportOptions.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach (var pendingRequest in _jobStore.GetPendingRequests())
        {
            await _jobQueue.QueueAsync(pendingRequest, stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            TableReportJobRequest request;
            try
            {
                request = await _jobQueue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await ExecuteJobAsync(request, stoppingToken);
        }
    }

    private async Task ExecuteJobAsync(TableReportJobRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var progress = new Progress<TableReportProgressModel>(state => _jobStore.UpdateProgress(request.JobId, state));
            _jobStore.UpdateProgress(request.JobId, new TableReportProgressModel
            {
                EstimatedDurationSeconds = Math.Max(0, request.EstimatedDurationSeconds),
                CurrentStageStartedOnUtc = DateTimeOffset.UtcNow,
                JobId = request.JobId,
                Message = "Starting report generation.",
                PercentComplete = 1,
                StartedOnUtc = DateTimeOffset.UtcNow,
                Stage = "Queued",
                UpdatedOnUtc = DateTimeOffset.UtcNow
            });

            using var executionTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            executionTimeout.CancelAfter(_exportOptions.TableReportRunningTimeout);

            TableReportExportResult report;
            try
            {
                report = await _tableReportService.GenerateExcelReportAsync(
                    request.Connection,
                    request.DatabaseName,
                    request.SelectedValues,
                    request.JobId,
                    progress,
                    request.IncludeTableProfileInfo,
                    request.IncludeTableDetailSheets,
                    executionTimeout.Token);
            }
            catch (OperationCanceledException) when (executionTimeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                _jobStore.Fail(request.JobId, $"Report generation timed out after {_exportOptions.TableReportRunningTimeout.TotalMinutes:0} minutes.");
                return;
            }

            _jobStore.Complete(request.JobId, report);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _jobStore.Fail(request.JobId, "Report generation was stopped because the application is shutting down.");
        }
        catch (Exception ex)
        {
            _jobStore.Fail(request.JobId, ex.Message);
        }
    }
}