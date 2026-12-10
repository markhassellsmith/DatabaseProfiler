using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SqliteConnectionBuilderTests
{
    [TestMethod]
    public void BuildConnectionString_UsesSqliteFilePath()
    {
        var sqliteFilePath = Path.Combine(Path.GetTempPath(), $"profiles-{Guid.NewGuid():N}.sqlite");
        try
        {
            File.WriteAllText(sqliteFilePath, string.Empty);

            var model = new ConnectionSessionModel
            {
                ProviderType = DatabaseProviderType.Sqlite,
                ServerName = sqliteFilePath,
                AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
            };

            var connectionString = model.BuildConnectionString();

            StringAssert.Contains(connectionString, $"Data Source={sqliteFilePath}");
            StringAssert.Contains(connectionString, "Mode=ReadWrite");
            StringAssert.Contains(connectionString, "Cache=Shared");
        }
        finally
        {
            if (File.Exists(sqliteFilePath))
            {
                File.Delete(sqliteFilePath);
            }
        }
    }

    [TestMethod]
    public void GetDisplayFileName_RemovesGeneratedUploadPrefix()
    {
        var storedPath = Path.Combine(
            Path.GetTempPath(),
            $"{new string('a', 32)}_AdventureWorks-sqlite.db");

        Assert.AreEqual("AdventureWorks-sqlite.db", SqliteConnectionBuilder.GetDisplayFileName(storedPath));
        Assert.AreEqual("AdventureWorks-sqlite", SqliteConnectionBuilder.GetDisplayDatabaseName(storedPath));
    }

    [TestMethod]
    public void BuildConnectionString_RejectsMissingSqliteFilePath()
    {
        var model = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Sqlite,
            ServerName = " "
        };

        Assert.ThrowsExactly<InvalidOperationException>(() => model.BuildConnectionString());
    }

    [TestMethod]
    public void BuildConnectionString_RejectsNonExistingSqliteFile()
    {
        var sqliteFilePath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.sqlite");
        var model = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Sqlite,
            ServerName = sqliteFilePath,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
        };

        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => model.BuildConnectionString());
        StringAssert.Contains(exception.Message, "SQLite database file was not found");
    }
}
