using System.Reflection;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Discovery.Providers;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class CheckConstraintColumnExtractorTests
{
    [TestMethod]
    public void ExtractColumns_AlphabetizesAndSeparatesMatchedColumns()
    {
        var result = CheckConstraintColumnExtractor.ExtractColumns(
            "([Start Date] >= '2020-01-01') AND ([Age] >= 18) AND ([EndDate] IS NULL)",
            ["Age", "EndDate", "Start Date", "Ignored"],
            DatabaseProviderType.SqlServer);

        Assert.AreEqual("Age, EndDate, [Start Date]", result);
    }

    [TestMethod]
    public void ExtractColumns_DoesNotMatchStringLiteralValues()
    {
        var result = CheckConstraintColumnExtractor.ExtractColumns(
            "Status IN ('Active', 'Inactive')",
            ["Status", "Active", "Inactive"],
            DatabaseProviderType.SqlServer);

        Assert.AreEqual("Status", result);
    }

    [TestMethod]
    public void ExtractColumns_UsesProviderDelimiterForSpaces()
    {
        Assert.AreEqual("[First Name], [Start Date]", CheckConstraintColumnExtractor.ExtractColumns(
            "[First Name] IS NOT NULL AND [Start Date] IS NOT NULL",
            ["Start Date", "First Name", "Other"],
            DatabaseProviderType.SqlServer));

        Assert.AreEqual("`First Name`, `Start Date`", CheckConstraintColumnExtractor.ExtractColumns(
            "`First Name` IS NOT NULL AND `Start Date` IS NOT NULL",
            ["Start Date", "First Name"],
            DatabaseProviderType.MySql));

        Assert.AreEqual("\"First Name\", \"Start Date\"", CheckConstraintColumnExtractor.ExtractColumns(
            "\"First Name\" IS NOT NULL AND \"Start Date\" IS NOT NULL",
            ["Start Date", "First Name"],
            DatabaseProviderType.PostgreSql));
    }

    [TestMethod]
    public void ExtractColumns_ReturnsNaWhenNoKnownColumnMatches()
    {
        var result = CheckConstraintColumnExtractor.ExtractColumns(
            "VALUE > 0",
            ["Age", "Rate"],
            DatabaseProviderType.SqlServer);

        Assert.AreEqual("N/A", result);
    }
}
