namespace DatabaseProfiler.App.Services.Reporting;

public sealed class ExportRobustnessOptions
{
    public TimeSpan SynchronousExportTimeout { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan TableReportRunningTimeout { get; set; } = TimeSpan.FromMinutes(30);

    public TimeSpan TableReportQueueTimeout { get; set; } = TimeSpan.FromMinutes(5);

    public int MaxQueuedTableReports { get; set; } = 16;

    public int MaxArtifactBytes { get; set; } = 256 * 1024 * 1024;
}
