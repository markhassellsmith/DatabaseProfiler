using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ConnectionSessionModelTests
{
    [TestMethod]
    public void BuildConnectionString_UsesMasterWhenCatalogMissing()
    {
        var model = new ConnectionSessionModel
        {
            ServerName = "localhost",
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough
        };

        var connectionString = model.BuildConnectionString(initialCatalog: " ");

        StringAssert.Contains(connectionString, "Initial Catalog=master");
        StringAssert.Contains(connectionString, "Integrated Security=True");
    }

    [TestMethod]
    public void BuildConnectionString_UsesSqlAuthenticationCredentials()
    {
        var model = new ConnectionSessionModel
        {
            ServerName = "dbserver",
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            UserName = "appuser",
            Password = "secret"
        };

        var connectionString = model.BuildConnectionString("AppDb");

        StringAssert.Contains(connectionString, "Data Source=dbserver");
        StringAssert.Contains(connectionString, "Initial Catalog=AppDb");
        StringAssert.Contains(connectionString, "Integrated Security=False");
        StringAssert.Contains(connectionString, "User ID=appuser");
        StringAssert.Contains(connectionString, "Password=secret");
    }
}
