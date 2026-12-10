using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Reporting;
using DatabaseProfiler.App.Services.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.FileProviders;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class UserSettingsStoreTests
{
    [TestMethod]
    [DataRow("Light")]
    [DataRow("LightColors")]
    [DataRow("LightAdobe")]
    public void SaveAndLoad_RoundTripsPersistedSettings(string theme)
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var services = new ServiceCollection();
            services.AddDataProtection();
            using var provider = services.BuildServiceProvider();
            var dataProtectionProvider = provider.GetRequiredService<IDataProtectionProvider>();

            var environment = new TestHostEnvironment(tempDirectory);
            var exportOptions = Options.Create(new ExportRobustnessOptions());
            var retentionOptions = Options.Create(new TableReportJobStoreOptions());
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["UserSettings:Directory"] = tempDirectory
                })
                .Build();
            var store = new UserSettingsStore(
                environment,
                dataProtectionProvider,
                exportOptions,
                retentionOptions,
                configuration);

            store.Save("anon:test", new UserSettingsModel
            {
                Theme = theme,
                ScriptDialect = ScriptDialectOption.MySql,
                SynchronousExportTimeoutMinutes = 25,
                TableReportRunningTimeoutMinutes = 45,
                MaxArtifactMegabytes = 512,
                IncludeTableProfileInfoByDefault = false,
                CompletedJobRetentionDays = 14,
                FailedJobRetentionDays = 5
            });

            var loaded = store.Load("anon:test");

            Assert.AreEqual(theme, loaded.Theme);
            Assert.AreEqual(ScriptDialectOption.MySql, loaded.ScriptDialect);
            Assert.AreEqual(25, loaded.SynchronousExportTimeoutMinutes);
            Assert.AreEqual(45, loaded.TableReportRunningTimeoutMinutes);
            Assert.AreEqual(512, loaded.MaxArtifactMegabytes);
            Assert.IsFalse(loaded.IncludeTableProfileInfoByDefault);
            Assert.AreEqual(14, loaded.CompletedJobRetentionDays);
            Assert.AreEqual(5, loaded.FailedJobRetentionDays);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, true);
            }
        }
    }

    [TestMethod]
    public void Save_NormalizesOutOfRangeValues()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var services = new ServiceCollection();
            services.AddDataProtection();
            using var provider = services.BuildServiceProvider();
            var store = new UserSettingsStore(
                new TestHostEnvironment(tempDirectory),
                provider.GetRequiredService<IDataProtectionProvider>(),
                Options.Create(new ExportRobustnessOptions()),
                Options.Create(new TableReportJobStoreOptions()),
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["UserSettings:Directory"] = tempDirectory
                    })
                    .Build());

            store.Save("anon:test", new UserSettingsModel
            {
                Theme = "Ocean",
                ScriptDialect = (ScriptDialectOption)999,
                SynchronousExportTimeoutMinutes = 500,
                TableReportRunningTimeoutMinutes = 1,
                MaxArtifactMegabytes = 1,
                CompletedJobRetentionDays = 999,
                FailedJobRetentionDays = 0
            });

            var loaded = store.Load("anon:test");

            Assert.AreEqual("Light", loaded.Theme);
            Assert.AreEqual(ScriptDialectOption.UseCurrentlySelectedProvider, loaded.ScriptDialect);
            Assert.AreEqual(120, loaded.SynchronousExportTimeoutMinutes);
            Assert.AreEqual(5, loaded.TableReportRunningTimeoutMinutes);
            Assert.AreEqual(16, loaded.MaxArtifactMegabytes);
            Assert.AreEqual(365, loaded.CompletedJobRetentionDays);
            Assert.AreEqual(1, loaded.FailedJobRetentionDays);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, true);
            }
        }
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string contentRootPath)
        {
            ContentRootPath = contentRootPath;
            EnvironmentName = Environments.Development;
            ApplicationName = "DatabaseProfiler.Tests";
        }

        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; }
        public string WebRootPath { get; set; } = string.Empty;
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
