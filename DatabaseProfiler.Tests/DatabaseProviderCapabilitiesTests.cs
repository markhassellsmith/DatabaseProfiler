using DatabaseProfiler.App.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class DatabaseProviderCapabilitiesTests
{
    [TestMethod]
    public void Supports_ReturnsTrueForSqlServerFeatures()
    {
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.SqlServer, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.SqlServer, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.SqlServer, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.SqlServer, DatabaseFeature.ScriptBrowser));
    }

    [TestMethod]
    public void Supports_ReturnsExpectedCapabilities_ForPostgreSqlAndFutureProviders()
    {
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.ScriptBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.Profiling));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.ScriptExport));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.Relationships));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.Erd));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.PostgreSql, DatabaseFeature.Reporting));

        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.ScriptBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.Profiling));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.Relationships));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.Reporting));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.ScriptExport));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MySql, DatabaseFeature.Erd));

        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.ScriptBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.Relationships));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.Profiling));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.Reporting));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.ScriptExport));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Oracle, DatabaseFeature.Erd));

        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.ScriptBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.Relationships));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.Constraints));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.ScriptExport));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.Erd));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.Profiling));
        Assert.IsFalse(DatabaseProviderCapabilities.Supports(DatabaseProviderType.Sqlite, DatabaseFeature.Reporting));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.ScriptBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.Relationships));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.Profiling));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.Reporting));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.ScriptExport));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.MicrosoftAccess, DatabaseFeature.Erd));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.ObjectBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.DatabaseListing));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.TableAndColumnDiscovery));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.ScriptBrowser));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.Relationships));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.Profiling));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.Reporting));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.ScriptExport));
        Assert.IsTrue(DatabaseProviderCapabilities.Supports(DatabaseProviderType.IBMDb2, DatabaseFeature.Erd));
    }

    [TestMethod]
    public void GetDisplayName_ReturnsExpectedProviderNames()
    {
        Assert.AreEqual("SQL Server", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.SqlServer));
        Assert.AreEqual("PostgreSQL", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.PostgreSql));
        Assert.AreEqual("Oracle", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.Oracle));
        Assert.AreEqual("MySQL", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.MySql));
        Assert.AreEqual("SQLite", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.Sqlite));
        Assert.AreEqual("IBM Db2", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.IBMDb2));
        Assert.AreEqual("Microsoft Access", DatabaseProviderCapabilities.GetDisplayName(DatabaseProviderType.MicrosoftAccess));
    }
}
