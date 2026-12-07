using DatabaseProfiler.App.Services.Reporting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ExcelExportFileNameTests
{
    [TestMethod]
    public void Create_UsesStandardServerDatabaseKindTimestampFormat()
    {
        var result = ExcelExportFileName.Create(
            "SQLHOST\\PROD",
            "Sales DB",
            "Relationships",
            new DateTimeOffset(2026, 12, 7, 13, 45, 9, TimeSpan.Zero));

        Assert.AreEqual("SQLHOST-PROD_Sales DB_Relationships_20261207_134509.xlsx", result);
    }

    [TestMethod]
    public void Create_NormalizesSqlServerPortAndInstanceSeparators()
    {
        var result = ExcelExportFileName.Create(
            "sqlhost,1433",
            "Orders",
            "Constraints",
            new DateTimeOffset(2026, 12, 7, 13, 45, 9, TimeSpan.Zero));

        Assert.AreEqual("sqlhost-1433_Orders_Constraints_20261207_134509.xlsx", result);
    }

    [TestMethod]
    public void Create_UsesFriendlyAccessFileName()
    {
        var result = ExcelExportFileName.Create(
            $"C:\\Temp\\{new string('A', 32)}_Inventory.accdb",
            "Inventory",
            "TableReport",
            new DateTimeOffset(2026, 12, 7, 13, 45, 9, TimeSpan.Zero));

        Assert.AreEqual("Inventory_Inventory_TableReport_20261207_134509.xlsx", result);
    }

    [TestMethod]
    public void Create_RemovesInvalidFileNameCharacters()
    {
        var timestamp = new DateTimeOffset(2026, 12, 7, 13, 45, 9, TimeSpan.Zero);
        var result = ExcelExportFileName.Create("Host:Name", "Db/Name", "Relationships", timestamp);

        foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
        {
            Assert.IsFalse(result.Contains(invalidCharacter));
        }

        Assert.EndsWith(".xlsx", result);
    }
}
