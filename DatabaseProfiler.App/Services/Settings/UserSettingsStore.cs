using System.Text.Json;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Reporting;
using DatabaseProfiler.App.Services.Theme;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Services.Settings;

public sealed class UserSettingsStore : IUserSettingsStore
{
    private const string ProtectionPurpose = "DatabaseProfiler.UserSettings.v1";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly IDataProtector _protector;
    private readonly string _settingsDirectory;
    private readonly ExportRobustnessOptions _exportOptions;
    private readonly TableReportJobStoreOptions _retentionOptions;
    private readonly object _sync = new();

    public UserSettingsStore(
        IHostEnvironment environment,
        IDataProtectionProvider dataProtectionProvider,
        IOptions<ExportRobustnessOptions> exportOptions,
        IOptions<TableReportJobStoreOptions> retentionOptions,
        IConfiguration configuration)
    {
        var localApplicationDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationDataDirectory))
        {
            localApplicationDataDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "UserData");
        }

        var configuredDirectory = configuration["UserSettings:Directory"];
        _settingsDirectory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(localApplicationDataDirectory, "DatabaseProfiler", "Settings")
            : configuredDirectory;
        Directory.CreateDirectory(_settingsDirectory);
        _protector = dataProtectionProvider.CreateProtector(ProtectionPurpose);
        _exportOptions = exportOptions.Value;
        _retentionOptions = retentionOptions.Value;
    }

    public UserSettingsModel Load(string userScopeId)
    {
        lock (_sync)
        {
            var filePath = ResolveFilePath(userScopeId);
            if (!File.Exists(filePath))
            {
                var defaults = CreateDefaults();
                Apply(defaults);
                return defaults;
            }

            try
            {
                var protectedPayload = File.ReadAllText(filePath);
                var payload = _protector.Unprotect(protectedPayload);
                var settings = JsonSerializer.Deserialize<UserSettingsModel>(payload, JsonOptions) ?? CreateDefaults();
                Apply(settings);
                return Normalize(settings);
            }
            catch
            {
                var defaults = CreateDefaults();
                Apply(defaults);
                return defaults;
            }
        }
    }

    public void Save(string userScopeId, UserSettingsModel settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_sync)
        {
            var normalized = Normalize(settings);
            var json = JsonSerializer.Serialize(normalized, JsonOptions);
            var protectedPayload = _protector.Protect(json);
            var filePath = ResolveFilePath(userScopeId);

            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var tempPath = filePath + ".tmp";
            File.WriteAllText(tempPath, protectedPayload);
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
            File.Move(tempPath, filePath);

            Apply(normalized);
        }
    }

    private UserSettingsModel CreateDefaults()
    {
        return Normalize(new UserSettingsModel
        {
            SynchronousExportTimeoutMinutes = (int)Math.Ceiling(_exportOptions.SynchronousExportTimeout.TotalMinutes),
            TableReportRunningTimeoutMinutes = (int)Math.Ceiling(_exportOptions.TableReportRunningTimeout.TotalMinutes),
            MaxArtifactMegabytes = (int)Math.Ceiling(_exportOptions.MaxArtifactBytes / 1024d / 1024d),
            CompletedJobRetentionDays = (int)Math.Ceiling(_retentionOptions.CompletedJobRetention.TotalDays),
            FailedJobRetentionDays = (int)Math.Ceiling(_retentionOptions.FailedJobRetention.TotalDays)
        });
    }

    private void Apply(UserSettingsModel settings)
    {
        _exportOptions.SynchronousExportTimeout = TimeSpan.FromMinutes(settings.SynchronousExportTimeoutMinutes);
        _exportOptions.TableReportRunningTimeout = TimeSpan.FromMinutes(settings.TableReportRunningTimeoutMinutes);
        _exportOptions.MaxArtifactBytes = settings.MaxArtifactMegabytes * 1024 * 1024;
        _retentionOptions.CompletedJobRetention = TimeSpan.FromDays(settings.CompletedJobRetentionDays);
        _retentionOptions.FailedJobRetention = TimeSpan.FromDays(settings.FailedJobRetentionDays);
    }

    private static UserSettingsModel Normalize(UserSettingsModel settings)
    {
        settings.SynchronousExportTimeoutMinutes = Math.Clamp(settings.SynchronousExportTimeoutMinutes, 1, 120);
        settings.TableReportRunningTimeoutMinutes = Math.Clamp(settings.TableReportRunningTimeoutMinutes, 5, 480);
        settings.MaxArtifactMegabytes = Math.Clamp(settings.MaxArtifactMegabytes, 16, 2048);
        settings.CompletedJobRetentionDays = Math.Clamp(settings.CompletedJobRetentionDays, 1, 365);
        settings.FailedJobRetentionDays = Math.Clamp(settings.FailedJobRetentionDays, 1, 90);

        if (!ThemeSessionState.TryParseTheme(settings.Theme, out _))
        {
            settings.Theme = "Light";
        }

        if (!Enum.IsDefined(settings.ScriptDialect))
        {
            settings.ScriptDialect = ScriptDialectOption.UseCurrentlySelectedProvider;
        }

        return settings;
    }

    private string ResolveFilePath(string userScopeId)
    {
        var scope = string.IsNullOrWhiteSpace(userScopeId) ? "anon:default" : userScopeId.Trim();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(scope))).ToLowerInvariant();
        return Path.Combine(_settingsDirectory, $"{hash}.json");
    }
}
