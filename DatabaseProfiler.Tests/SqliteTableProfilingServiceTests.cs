using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using DatabaseProfiler.App.Services.Profiling;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SqliteTableProfilingServiceTests
{
    [TestMethod]
    public async Task ProfileTableAsync_ProfilesNumericAndTextColumns()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"database-profiler-profile-{Guid.NewGuid():N}.sqlite");

        try
        {
            await CreateFixtureDatabaseAsync(filePath);

            var provider = new SqliteMetadataProvider();
            var connection = new ConnectionSessionModel
            {
                ProviderType = DatabaseProviderType.Sqlite,
                ServerName = filePath,
                AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
            };

            var databaseName = (await provider.ListDatabasesAsync(connection, CancellationToken.None)).Single();

            var service = new TableProfilingService(Options.Create(new TableProfilingPolicyOptions()));
            var result = await service.ProfileTableAsync(
                connection,
                databaseName,
                string.Empty,
                "posts",
                CancellationToken.None);

            Assert.AreEqual("posts", result.SelectedTableName);
            Assert.IsTrue(result.RowCount > 0);
            Assert.IsTrue(result.Columns.Count >= 3);

            var ageColumn = result.Columns.Single(column => column.Name == "age");
            Assert.IsFalse(string.IsNullOrWhiteSpace(ageColumn.AverageValue));
            Assert.IsFalse(string.IsNullOrWhiteSpace(ageColumn.CountDistinct));

            var titleColumn = result.Columns.Single(column => column.Name == "title");
            Assert.IsTrue(titleColumn.MinLength.HasValue);
            Assert.IsTrue(titleColumn.MaxLengthObserved.HasValue);
            Assert.IsFalse(string.IsNullOrWhiteSpace(titleColumn.MostFrequentValue));
        }
        finally
        {
            if (File.Exists(filePath))
            {
                try
                {
                    File.Delete(filePath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static async Task CreateFixtureDatabaseAsync(string filePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        };
        await using var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE posts (
                id INTEGER PRIMARY KEY,
                title TEXT NOT NULL,
                age INTEGER,
                created_at TEXT
            );

            INSERT INTO posts(id, title, age, created_at)
            VALUES
                (1, 'Hello', 10, '2026-01-01T10:00:00Z'),
                (2, 'Hello', 20, '2026-01-03T10:00:00Z'),
                (3, 'World', NULL, '2026-01-05T10:00:00Z');
            """;
        await command.ExecuteNonQueryAsync();
    }
}
