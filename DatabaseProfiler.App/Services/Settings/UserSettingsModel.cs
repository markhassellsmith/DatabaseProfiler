using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Settings;

public sealed class UserSettingsModel
{
    public string Theme { get; set; } = "Light";

    public ScriptDialectOption ScriptDialect { get; set; } = ScriptDialectOption.UseCurrentlySelectedProvider;

    public int SynchronousExportTimeoutMinutes { get; set; } = 10;

    public int TableReportRunningTimeoutMinutes { get; set; } = 30;

    public int MaxArtifactMegabytes { get; set; } = 256;

    public bool IncludeTableProfileInfoByDefault { get; set; } = true;

    public int CompletedJobRetentionDays { get; set; } = 7;

    public int FailedJobRetentionDays { get; set; } = 2;
}
