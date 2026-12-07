using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.Tests.TestDoubles;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ConnectionSessionStateTests
{
    [TestMethod]
    public void SetConnection_AndGetConnection_RoundTripModel()
    {
        var session = new InMemorySession();
        var expected = new ConnectionSessionModel
        {
            ServerName = "localhost",
            UserName = "sa",
            Password = "pw",
            AuthenticationMethod = AuthenticationMethod.SqlServer
        };

        session.SetConnection(expected);

        var actual = session.GetConnection();

        Assert.IsNotNull(actual);
        Assert.AreEqual("localhost", actual.ServerName);
        Assert.AreEqual("sa", actual.UserName);
        Assert.AreEqual(AuthenticationMethod.SqlServer, actual.AuthenticationMethod);
    }

    [TestMethod]
    public void SetDatabaseSelection_ClearsObjectAndColumnSelection()
    {
        var session = new InMemorySession();
        session.SetConnection(new ConnectionSessionModel
        {
            SelectedDatabaseName = "OldDb",
            SelectedObjectKind = "View",
            SelectedObjectSchemaName = "dbo",
            SelectedObjectName = "vItems",
            SelectedColumnName = "Name"
        });

        session.SetDatabaseSelection("NewDb");

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        Assert.AreEqual("NewDb", model.SelectedDatabaseName);
        Assert.IsNull(model.SelectedObjectKind);
        Assert.IsNull(model.SelectedObjectSchemaName);
        Assert.IsNull(model.SelectedObjectName);
        Assert.IsNull(model.SelectedColumnName);
    }

    [TestMethod]
    public void SetReportTableSelection_RemovesBlankAndDeduplicatesCaseInsensitive()
    {
        var session = new InMemorySession();

        session.SetReportTableSelection(new[] { "dbo|Orders", " ", "DBO|ORDERS", "sales|Invoices" }, includeTableProfileInfo: false);

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        CollectionAssert.AreEqual(new[] { "dbo|Orders", "sales|Invoices" }, model.SelectedReportTableValues);
        Assert.IsFalse(model.IncludeTableProfileInfo);
    }

    [TestMethod]
    public void SetObjectSelection_UpdatesSelectionAndClearsColumn()
    {
        var session = new InMemorySession();
        session.SetConnection(new ConnectionSessionModel { SelectedColumnName = "OldColumn" });

        session.SetObjectSelection("AppDb", "Procedure", "dbo", "usp_DoWork");

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        Assert.AreEqual("AppDb", model.SelectedDatabaseName);
        Assert.AreEqual("Procedure", model.SelectedObjectKind);
        Assert.AreEqual("dbo", model.SelectedObjectSchemaName);
        Assert.AreEqual("usp_DoWork", model.SelectedObjectName);
        Assert.IsNull(model.SelectedColumnName);
    }

    [TestMethod]
    public void SetSchemaScope_SingleValueUsesCanonicalEncoding()
    {
        var session = new InMemorySession();

        session.SetSchemaScope("Sales,East");

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        Assert.AreEqual("Sales%2CEast", model.SelectedSchemaScope);
    }

    [TestMethod]
    public void SetSchemaScopes_AndGetSchemaScopes_UsesCanonicalEncoding()
    {
        var session = new InMemorySession();

        session.SetSchemaScopes(new[] { " sales,east ", "HR", "hr" });

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        Assert.AreEqual("HR,sales%2Ceast", model.SelectedSchemaScope);
        Assert.IsTrue(model.SchemaScopeIsInitialized);

        var decoded = session.GetSchemaScopes();
        CollectionAssert.AreEqual(new[] { "HR", "sales,east" }, decoded.ToArray());
    }

    [TestMethod]
    public void SetSchemaScopes_FullAvailableSetStoresAllSchemasSentinel()
    {
        var session = new InMemorySession();

        session.SetSchemaScopes(
            new[] { "Sales", "HR" },
            new[] { "HR", "Sales" });

        Assert.IsNull(session.GetConnection()?.SelectedSchemaScope);
    }

    [TestMethod]
    public void SetSchemaScopes_EmptySelectionStoresNoneSentinel()
    {
        var session = new InMemorySession();

        session.SetSchemaScopes([], new[] { "HR", "Sales" });

        Assert.AreEqual(string.Empty, session.GetConnection()?.SelectedSchemaScope);
    }

    [TestMethod]
    public void SetSchemaScope_NullStoresAllSchemasSentinel()
    {
        var session = new InMemorySession();

        session.SetSchemaScope(null);

        Assert.IsNull(session.GetConnection()?.SelectedSchemaScope);
    }

    [TestMethod]
    public void SetSchemaScopes_SubsetStoresCanonicalSelection()
    {
        var session = new InMemorySession();

        session.SetSchemaScopes(
            new[] { "Sales" },
            new[] { "HR", "Sales" });

        Assert.AreEqual("Sales", session.GetConnection()?.SelectedSchemaScope);
    }

    [TestMethod]
    public void SetDatabaseSelection_ClearsSchemaInitializationWhenDatabaseChanges()
    {
        var session = new InMemorySession();
        session.SetConnection(new ConnectionSessionModel
        {
            SelectedDatabaseName = "OldDb",
            SelectedSchemaScope = "HR",
            SchemaScopeIsInitialized = true
        });

        session.SetDatabaseSelection("NewDb");

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        Assert.IsFalse(model.SchemaScopeIsInitialized);
        Assert.IsNull(model.SelectedSchemaScope);
    }

    [TestMethod]
    public void SetColumnBrowserSort_AndSetProfilingSort_PersistSortSettings()
    {
        var session = new InMemorySession();

        session.SetColumnBrowserSort("Name", sortDescending: true);
        session.SetProfilingSort("NullPercent", sortDescending: false);

        var model = session.GetConnection();
        Assert.IsNotNull(model);
        Assert.AreEqual("Name", model.ColumnBrowserSortColumn);
        Assert.IsTrue(model.ColumnBrowserSortDescending);
        Assert.AreEqual("NullPercent", model.ProfilingSortColumn);
        Assert.IsFalse(model.ProfilingSortDescending);
    }
}
