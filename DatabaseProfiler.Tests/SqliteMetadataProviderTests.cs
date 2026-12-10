using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Discovery.Providers;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SqliteMetadataProviderTests
{
    [TestMethod]
    public async Task DiscoversRealSampleDatabases()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var folder = Path.Combine(documents, "Database Types Documents", "SQLite files");
        var files = new[]
        {
            Path.Combine(folder, "AdventureWorks-sqlite.db"),
            Path.Combine(folder, "Chinook_Sqlite.sqlite")
        };

        foreach (var filePath in files)
        {
            if (!File.Exists(filePath))
            {
                continue;
            }

            var provider = new SqliteMetadataProvider();
            var connection = new ConnectionSessionModel
            {
                ProviderType = DatabaseProviderType.Sqlite,
                ServerName = filePath,
                AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
            };

            await provider.CanConnectAsync(connection, CancellationToken.None);
            var databases = await provider.ListDatabasesAsync(connection, CancellationToken.None);
            Assert.AreEqual(1, databases.Count);

            var tables = await provider.DiscoverTablesAsync(connection, databases[0], CancellationToken.None);
            Assert.IsTrue(tables.Count > 0, $"No tables discovered in {Path.GetFileName(filePath)}.");

            var browser = await provider.DiscoverObjectBrowserAsync(connection, databases[0], CancellationToken.None);
            Assert.AreEqual(tables.Count, browser.TableCount);
        }
    }

    [TestMethod]
    public async Task DiscoversTablesColumnsRelationshipsAndScripts()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"database-profiler-{Guid.NewGuid():N}.sqlite");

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

            await provider.CanConnectAsync(connection, CancellationToken.None);

            var databases = await provider.ListDatabasesAsync(connection, CancellationToken.None);
            Assert.AreEqual(1, databases.Count);

            var tables = await provider.DiscoverTablesAsync(connection, databases[0], CancellationToken.None);
            Assert.AreEqual(2, tables.Count);
            Assert.IsTrue(tables.Any(table => table.Name == "authors"));
            Assert.IsTrue(tables.Any(table => table.Name == "posts"));

            var columns = await provider.DiscoverColumnsAsync(connection, databases[0], string.Empty, "posts", CancellationToken.None);
            Assert.IsTrue(columns.Any(column => column.Name == "id" && column.IsPrimaryKey));
            Assert.IsTrue(columns.Any(column => column.Name == "author_id" && column.IsForeignKey));

            var authorColumns = await provider.DiscoverColumnsAsync(connection, databases[0], string.Empty, "authors", CancellationToken.None);
            var displayName = authorColumns.Single(column => column.Name == "display_name");
            Assert.AreEqual("NVARCHAR", displayName.DataType);
            Assert.AreEqual("70", displayName.LengthDisplay);

            var balance = authorColumns.Single(column => column.Name == "balance");
            Assert.AreEqual("DECIMAL", balance.DataType);
            Assert.AreEqual("10,2", balance.LengthDisplay);

            var legacyCount = authorColumns.Single(column => column.Name == "legacy_count");
            Assert.AreEqual("INTEGER(11)", legacyCount.DataType);
            Assert.AreEqual(string.Empty, legacyCount.LengthDisplay);

            var browser = await provider.DiscoverObjectBrowserAsync(connection, databases[0], CancellationToken.None);
            Assert.AreEqual(2, browser.TableCount);
            Assert.AreEqual(1, browser.ViewCount);

            var nativeTableScript = await provider.DiscoverObjectScriptAsync(
                connection,
                databases[0],
                "Table",
                string.Empty,
                "authors",
                ScriptDialectOption.Sqlite,
                CancellationToken.None);
            StringAssert.Contains(nativeTableScript, "CREATE TABLE authors");
            StringAssert.Contains(nativeTableScript, "NVARCHAR(70)");
            Assert.IsFalse(nativeTableScript!.Contains("SQL-92/ANSI-oriented", StringComparison.Ordinal));

            var ansiTableScript = await provider.DiscoverObjectScriptAsync(
                connection,
                databases[0],
                "Table",
                string.Empty,
                "authors",
                ScriptDialectOption.AnsiSql,
                CancellationToken.None);
            StringAssert.Contains(ansiTableScript, "SQL-92/ANSI-oriented subset");
            StringAssert.Contains(ansiTableScript, "VARCHAR(70)");
            StringAssert.Contains(ansiTableScript, "DECIMAL(10,2)");

            var relationships = await provider.DiscoverRelationshipsAsync(connection, databases[0], CancellationToken.None);
            Assert.AreEqual(1, relationships.RelationshipCount);
            Assert.AreEqual("posts", relationships.Relationships[0].ChildTable);
            Assert.AreEqual("authors", relationships.Relationships[0].ParentTable);

            var constraints = await provider.DiscoverConstraintsAsync(connection, databases[0], CancellationToken.None);
            Assert.IsTrue(constraints.PrimaryKeyCount > 0);
            Assert.IsTrue(constraints.ForeignKeyCount > 0);
            Assert.IsTrue(constraints.UniqueCount > 0);
            Assert.IsTrue(constraints.CheckCount > 0);

            var ageCheck = constraints.Constraints.Single(constraint =>
                constraint.Type == ConstraintType.Check
                && constraint.TableName == "posts"
                && constraint.CheckCondition.Contains("age", StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual("age", ageCheck.Columns);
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
                    // SQLite can briefly retain a handle on Windows; the OS temp folder cleanup is sufficient.
                }
                catch (UnauthorizedAccessException)
                {
                    // SQLite can briefly retain a handle on Windows; the OS temp folder cleanup is sufficient.
                }
            }
        }
    }

    [TestMethod]
    public async Task CanConnectAsync_ReturnsHelpfulErrorForMissingFile()
    {
        var provider = new SqliteMetadataProvider();
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-provider-{Guid.NewGuid():N}.sqlite");
        var connection = new ConnectionSessionModel
        {
            ProviderType = DatabaseProviderType.Sqlite,
            ServerName = missingPath,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
        };

        var ex = await Assert.ThrowsExactlyAsync<DatabaseMetadataProviderException>(
            () => provider.CanConnectAsync(connection, CancellationToken.None));

        StringAssert.Contains(ex.Message, "SQLite database file was not found");
    }

    private static async Task CreateFixtureDatabaseAsync(string filePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
            DefaultTimeout = 5
        };

        await using var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE authors (
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                email TEXT UNIQUE,
                display_name NVARCHAR(70),
                balance DECIMAL(10,2),
                legacy_count INTEGER(11)
            );

            CREATE TABLE posts (
                id INTEGER PRIMARY KEY,
                author_id INTEGER NOT NULL,
                title TEXT NOT NULL,
                age INTEGER CHECK (age >= 0),
                FOREIGN KEY (author_id) REFERENCES authors(id) ON DELETE CASCADE
            );

            CREATE INDEX idx_posts_author_id ON posts(author_id);

            CREATE VIEW post_titles AS
            SELECT id, title FROM posts;
            """;
        await command.ExecuteNonQueryAsync();
    }
}
