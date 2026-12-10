using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Pages.Connections;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ConnectionsPageTests
{
    [TestMethod]
    public async Task OnPostAsync_SavedSqliteProfileWithoutUpload_RequiresBrowsePerSession()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var context = new DefaultHttpContext { Session = new InMemorySession() };
            var savedStore = new TestSavedConnectionStore
            {
                PayloadToLoad = new SavedConnectionPayload
                {
                    ProviderType = DatabaseProviderType.Sqlite,
                    AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
                    ServerName = "Chinook_Sqlite_Testing.sqlite"
                }
            };

            var resolver = new TrackingProviderResolver();
            var uploadStore = new SessionUploadStore(new TestWebHostEnvironment(tempRoot), NullLogger<SessionUploadStore>.Instance);
            var page = new IndexModel(resolver, savedStore, uploadStore)
            {
                PageContext = new PageContext { HttpContext = context },
                SelectedSavedConnectionId = "saved-1"
            };

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.IsInstanceOfType<PageResult>(result);
            Assert.IsFalse(resolver.ResolveWasCalled);
            var errors = page.ModelState[nameof(page.Input.ServerName)]?.Errors;
            Assert.IsNotNull(errors);
            Assert.IsTrue(errors.Count > 0);
            StringAssert.Contains(errors[0].ErrorMessage, "Saved SQLite profiles require selecting the database file with Browse");
        }
        finally
        {
            DeleteDirectory(tempRoot);
        }
    }

    [TestMethod]
    public void SelectedSavedConnectionId_BindsFromGetQuery()
    {
        var property = typeof(IndexModel).GetProperty(nameof(IndexModel.SelectedSavedConnectionId));

        Assert.IsNotNull(property);
        var attribute = property.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.BindPropertyAttribute), true)
            .Cast<Microsoft.AspNetCore.Mvc.BindPropertyAttribute>()
            .Single();
        Assert.IsTrue(attribute.SupportsGet);
    }

    [TestMethod]
    public void OnGet_SavedSqliteProfileHydratesProviderAndAuthentication()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var context = new DefaultHttpContext { Session = new InMemorySession() };
            var savedStore = new TestSavedConnectionStore
            {
                PayloadToLoad = new SavedConnectionPayload
                {
                    ProviderType = DatabaseProviderType.Sqlite,
                    AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
                    ServerName = "92e375478529468bbf015ab377b102ee_Chinook_Sqlite_Testing.sqlite"
                }
            };

            var resolver = new TrackingProviderResolver();
            var uploadStore = new SessionUploadStore(new TestWebHostEnvironment(tempRoot), NullLogger<SessionUploadStore>.Instance);
            var page = new IndexModel(resolver, savedStore, uploadStore)
            {
                PageContext = new PageContext { HttpContext = context },
                SelectedSavedConnectionId = "saved-sqlite"
            };

            page.OnGet();

            Assert.AreEqual(DatabaseProviderType.Sqlite, page.Input.ProviderType);
            Assert.AreEqual(AuthenticationMethod.WindowsTrustedPassThrough, page.Input.AuthenticationMethod);
            Assert.AreEqual(string.Empty, page.Input.ServerName);
            Assert.AreEqual("Chinook_Sqlite_Testing.sqlite", page.SqliteSelectedFileName);
        }
        finally
        {
            DeleteDirectory(tempRoot);
        }
    }

    [TestMethod]
    public async Task OnPostAsync_SaveAsNewSqliteConnection_StoresFriendlyFileNameNotUploadPath()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var context = new DefaultHttpContext { Session = new InMemorySession() };
            var savedStore = new TestSavedConnectionStore();
            var resolver = new TrackingProviderResolver();
            var uploadStore = new SessionUploadStore(new TestWebHostEnvironment(tempRoot), NullLogger<SessionUploadStore>.Instance);
            var page = new IndexModel(resolver, savedStore, uploadStore)
            {
                PageContext = new PageContext { HttpContext = context },
                SaveAsNewConnection = true,
                Input = new ConnectionInputModel
                {
                    ProviderType = DatabaseProviderType.Sqlite,
                    AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
                }
            };

            await using var stream = new MemoryStream(new byte[] { 1, 2, 3, 4 });
            page.SqliteDatabaseFile = new FormFile(stream, 0, stream.Length, "SqliteDatabaseFile", "Chinook_Sqlite_Testing.sqlite");

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.IsInstanceOfType<RedirectToPageResult>(result);
            Assert.IsNotNull(savedStore.LastSavedPayload);
            Assert.AreEqual("Chinook_Sqlite_Testing.sqlite", savedStore.LastSavedPayload.ServerName);
            Assert.IsFalse(savedStore.LastSavedPayload.ServerName.Contains("SqliteUploads", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            DeleteDirectory(tempRoot);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }

    private sealed class TestSavedConnectionStore : ISavedConnectionStore
    {
        public SavedConnectionPayload? PayloadToLoad { get; set; }
        public SavedConnectionPayload? LastSavedPayload { get; private set; }

        public IReadOnlyList<SavedConnectionProfile> ListProfiles(string userScopeId) => [];

        public SavedConnectionPayload LoadPayload(string userScopeId, string profileId)
        {
            if (PayloadToLoad is null)
            {
                throw new InvalidOperationException("No payload configured.");
            }

            return PayloadToLoad;
        }

        public SavedConnectionProfile SaveNewProfile(string userScopeId, string name, SavedConnectionPayload payload)
        {
            LastSavedPayload = payload;
            return new SavedConnectionProfile
            {
                Id = "profile-1",
                Name = name,
                CreatedOnUtc = DateTimeOffset.UtcNow,
                UpdatedOnUtc = DateTimeOffset.UtcNow
            };
        }

        public SavedConnectionProfile UpdateProfile(string userScopeId, string profileId, string name, SavedConnectionPayload payload)
        {
            throw new NotImplementedException();
        }

        public void DeleteProfile(string userScopeId, string profileId)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class TrackingProviderResolver : IDatabaseMetadataProviderResolver
    {
        public bool ResolveWasCalled { get; private set; }

        public IDatabaseMetadataProvider Resolve(ConnectionSessionModel connection)
        {
            ResolveWasCalled = true;
            return new PassingMetadataProvider(connection.ProviderType);
        }
    }

    private sealed class PassingMetadataProvider : IDatabaseMetadataProvider
    {
        public PassingMetadataProvider(DatabaseProviderType providerType)
        {
            ProviderType = providerType;
        }

        public DatabaseProviderType ProviderType { get; }

        public Task CanConnectAsync(ConnectionSessionModel connection, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ListDatabasesAsync(ConnectionSessionModel connection, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<SchemaTableModel>> DiscoverTablesAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SchemaTableModel>>([]);

        public Task<IReadOnlyList<SchemaColumnModel>> DiscoverColumnsAsync(ConnectionSessionModel connection, string databaseName, string schemaName, string tableName, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SchemaColumnModel>>([]);

        public Task<SchemaBrowserViewModel> DiscoverObjectBrowserAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
            => Task.FromResult(new SchemaBrowserViewModel());

        public Task<string?> DiscoverObjectScriptAsync(ConnectionSessionModel connection, string databaseName, string objectKind, string objectSchemaName, string objectName, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);

        public Task<RelationshipBrowserViewModel> DiscoverRelationshipsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
            => Task.FromResult(new RelationshipBrowserViewModel { Relationships = [] });

        public Task<ConstraintBrowserViewModel> DiscoverConstraintsAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
            => Task.FromResult(new ConstraintBrowserViewModel());

        public Task<IReadOnlyList<SchemaTriggerModel>> DiscoverTriggersAsync(ConnectionSessionModel connection, string databaseName, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SchemaTriggerModel>>([]);
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public TestWebHostEnvironment(string contentRootPath)
        {
            ContentRootPath = contentRootPath;
            ContentRootFileProvider = new NullFileProvider();
            EnvironmentName = Environments.Development;
            ApplicationName = "DatabaseProfiler.Tests";
            WebRootPath = string.Empty;
            WebRootFileProvider = new NullFileProvider();
        }

        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; }
        public string WebRootPath { get; set; }
        public IFileProvider WebRootFileProvider { get; set; }
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; }
    }
}
