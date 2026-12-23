using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Reporting;
using DatabaseProfiler.App.Services.Scripting;
using DatabaseProfiler.App.Services.Settings;
using Microsoft.AspNetCore.DataProtection;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

// Configure persistent per-user storage and Data Protection keys
var localApplicationDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
if (string.IsNullOrWhiteSpace(localApplicationDataDirectory))
{
    localApplicationDataDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "UserData");
}

var userDataDirectory = Path.Combine(localApplicationDataDirectory, "DatabaseProfiler");
var keysDirectory = Path.Combine(userDataDirectory, "DataProtectionKeys");
var savedConnectionsDirectory = Path.Combine(userDataDirectory, "Connections");

Directory.CreateDirectory(keysDirectory);
Directory.CreateDirectory(savedConnectionsDirectory);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory))
    .SetApplicationName("DatabaseProfiler.App");

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.IdleTimeout = TimeSpan.FromMinutes(20);
});
builder.Services.Configure<SavedConnectionsOptions>(options =>
{
    options.ProfilesDirectoryPath = savedConnectionsDirectory;
});
builder.Services.AddSingleton<ISavedConnectionStore, SavedConnectionStore>();
builder.Services.AddSingleton<SqlServerMetadataProvider>();
builder.Services.AddSingleton<PostgreSqlMetadataProvider>();
builder.Services.AddSingleton<OracleMetadataProvider>();
builder.Services.AddSingleton<MySqlMetadataProvider>();
builder.Services.AddSingleton<Db2MetadataProvider>();
builder.Services.AddSingleton<MicrosoftAccessMetadataProvider>();
builder.Services.AddSingleton<SqliteMetadataProvider>();
builder.Services.AddSingleton<IDatabaseMetadataProviderResolver, DatabaseMetadataProviderResolver>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Discovery.SchemaDiscoveryService>();
builder.Services.Configure<DatabaseProfiler.App.Services.Profiling.TableProfilingPolicyOptions>(builder.Configuration.GetSection("TableReports:Profiling"));
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Profiling.TableProfilingService>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.TableReportService>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.RelationshipReportService>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.ConstraintReportService>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.ErdGenerationService>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.ErdDiagramGraphBuilder>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.IErdLayoutStore, DatabaseProfiler.App.Services.Reporting.ErdLayoutStore>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Scripting.ScriptExportService>();
builder.Services.AddSingleton<DatabaseProfiler.App.Services.Reporting.TableReportJobStore>();
builder.Services.AddSingleton<ITableReportJobQueue, TableReportJobQueue>();
builder.Services.AddHostedService<TableReportBackgroundService>();
builder.Services.AddSingleton<SessionUploadStore>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<SessionUploadStore>());
builder.Services.Configure<TableReportJobStoreOptions>(builder.Configuration.GetSection("TableReports:Retention"));
builder.Services.Configure<ExportRobustnessOptions>(builder.Configuration.GetSection("TableReports:Exports"));
builder.Services.AddSingleton<IUserSettingsStore, UserSettingsStore>();
builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromMinutes(10);
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseSession();

app.Use(async (context, next) =>
{
    context.RequestServices.GetRequiredService<SessionUploadStore>().TouchSession(context.Session.Id);
    await next();
});

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

// Launch browser only when explicitly requested for desktop use
if (args.Contains("--desktop"))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "http://localhost:5000",
            UseShellExecute = true
        });
    });
}

app.Run();