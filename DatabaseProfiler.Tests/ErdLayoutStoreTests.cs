using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Reporting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ErdLayoutStoreTests
{
    [TestMethod]
    public void SaveAndLoad_RoundTripsLayoutForMatchingScope()
    {
        var tempDirectory = CreateTempDirectory();

        try
        {
            using var provider = BuildServiceProvider();
            var store = CreateStore(tempDirectory, provider.GetRequiredService<IDataProtectionProvider>());

            var state = new ErdLayoutState
            {
                SchemaScopeKey = "sales",
                LayoutMode = "manual",
                SpacingMode = "spacious",
                FontMode = "large",
                ZoomScale = 1.4,
                Nodes =
                [
                    new ErdNodeLayoutState { NodeKey = "dbo.Customers", X = 240, Y = 360, IsLocked = true }
                ],
                Annotations =
                [
                    new ErdAnnotationDto("a-1", "Customer anchor", 210, 300, "canvas", null, null)
                ]
            };

            store.Save("anon:test-user", "SqlServer", "SalesDb", "sales", state);

            var loaded = store.Load("anon:test-user", "SqlServer", "SalesDb", "sales");

            Assert.IsNotNull(loaded);
            Assert.AreEqual("sales", loaded.SchemaScopeKey);
            Assert.AreEqual("manual", loaded.LayoutMode);
            Assert.AreEqual("spacious", loaded.SpacingMode);
            Assert.AreEqual("large", loaded.FontMode);
            Assert.AreEqual(1.4, loaded.ZoomScale, 0.0001);
            Assert.AreEqual(1, loaded.Nodes.Count);
            Assert.AreEqual("dbo.Customers", loaded.Nodes[0].NodeKey);
            Assert.AreEqual(240d, loaded.Nodes[0].X, 0.0001);
            Assert.AreEqual(360d, loaded.Nodes[0].Y, 0.0001);
            Assert.IsTrue(loaded.Nodes[0].IsLocked);
            Assert.AreEqual(1, loaded.Annotations.Count);
            Assert.AreEqual("a-1", loaded.Annotations[0].AnnotationKey);
            Assert.AreEqual("Customer anchor", loaded.Annotations[0].Text);
        }
        finally
        {
            DeleteDirectory(tempDirectory);
        }
    }

    [TestMethod]
    public void Save_NormalizesInvalidValues_AndScopesByContext()
    {
        var tempDirectory = CreateTempDirectory();

        try
        {
            using var provider = BuildServiceProvider();
            var store = CreateStore(tempDirectory, provider.GetRequiredService<IDataProtectionProvider>());

            store.Save("anon:user-a", "SqlServer", "SalesDb", "  SALES  ", new ErdLayoutState
            {
                SchemaScopeKey = "",
                LayoutMode = "unsupported",
                SpacingMode = "wide",
                FontMode = "tiny",
                ZoomScale = 9,
                Nodes =
                [
                    new ErdNodeLayoutState { NodeKey = " ", X = 1, Y = 2, IsLocked = false },
                    new ErdNodeLayoutState { NodeKey = "dbo.Orders", X = 55, Y = 77, IsLocked = true }
                ],
                Annotations =
                [
                    new ErdAnnotationDto("", "missing key", 0, 0, "canvas", null, null),
                    new ErdAnnotationDto("a-1", "", 0, 0, "canvas", null, null),
                    new ErdAnnotationDto("a-2", " Note ", 40, 50, "", "", "")
                ]
            });

            var loaded = store.Load("anon:user-a", "SqlServer", "SalesDb", "sales");

            Assert.IsNotNull(loaded);
            Assert.AreEqual("sales", loaded.SchemaScopeKey);
            Assert.AreEqual("auto", loaded.LayoutMode);
            Assert.AreEqual("normal", loaded.SpacingMode);
            Assert.AreEqual("medium", loaded.FontMode);
            Assert.AreEqual(2.5, loaded.ZoomScale, 0.0001);
            Assert.AreEqual(1, loaded.Nodes.Count);
            Assert.AreEqual("dbo.Orders", loaded.Nodes[0].NodeKey);
            Assert.AreEqual(1, loaded.Annotations.Count);
            Assert.AreEqual("a-2", loaded.Annotations[0].AnnotationKey);
            Assert.AreEqual("Note", loaded.Annotations[0].Text);
            Assert.AreEqual("canvas", loaded.Annotations[0].AnchorType);
            Assert.IsNull(loaded.Annotations[0].AnchorKey);
            Assert.IsNull(loaded.Annotations[0].StyleKey);

            Assert.IsNull(store.Load("anon:user-b", "SqlServer", "SalesDb", "sales"));
            Assert.IsNull(store.Load("anon:user-a", "SqlServer", "SalesDb", "hr"));
            Assert.IsNull(store.Load("anon:user-a", "PostgreSql", "SalesDb", "sales"));
        }
        finally
        {
            DeleteDirectory(tempDirectory);
        }
    }

    [TestMethod]
    public void Delete_RemovesSavedLayoutForMatchingScope()
    {
        var tempDirectory = CreateTempDirectory();

        try
        {
            using var provider = BuildServiceProvider();
            var store = CreateStore(tempDirectory, provider.GetRequiredService<IDataProtectionProvider>());

            store.Save("anon:test-user", "SqlServer", "SalesDb", "all", new ErdLayoutState());

            var removed = store.Delete("anon:test-user", "SqlServer", "SalesDb", "all");

            Assert.IsTrue(removed);
            Assert.IsNull(store.Load("anon:test-user", "SqlServer", "SalesDb", "all"));
            Assert.IsFalse(store.Delete("anon:test-user", "SqlServer", "SalesDb", "all"));
        }
        finally
        {
            DeleteDirectory(tempDirectory);
        }
    }

    private static ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        return services.BuildServiceProvider();
    }

    private static ErdLayoutStore CreateStore(string directory, IDataProtectionProvider protector)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ErdLayouts:Directory"] = directory
            })
            .Build();

        return new ErdLayoutStore(
            new TestHostEnvironment(directory),
            protector,
            configuration);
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
