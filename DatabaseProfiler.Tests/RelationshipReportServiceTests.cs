using System.IO;
using System.Linq;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Reporting;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class RelationshipReportServiceTests
{
    private readonly RelationshipReportService _service = new();

    [TestMethod]
    public void GenerateExcelReport_CreatesWorkbook_WhenNoRelationshipsExist()
    {
        var model = new RelationshipBrowserViewModel
        {
            Relationships = []
        };

        var result = _service.GenerateExcelReport(model, "TestServer", "TestDatabase");

        using var stream = new MemoryStream(result.Content);
        using var document = SpreadsheetDocument.Open(stream, false);
        var sheets = document.WorkbookPart?.Workbook.Sheets;

        Assert.IsNotNull(sheets);
        Assert.AreEqual(1, sheets.Count());
    }

    [TestMethod]
    public void GenerateExcelReport_SanitizesInvalidXmlCharacters_InRelationshipValues()
    {
        var model = new RelationshipBrowserViewModel
        {
            Relationships =
            [
                new RelationshipModel
                {
                    Type = RelationshipType.Explicit,
                    Confidence = ConfidenceLevel.NotApplicable,
                    ConstraintName = "FK\0_Customers_Orders",
                    ParentSchema = string.Empty,
                    ParentTable = "Customers\0",
                    ParentColumn = "Id",
                    ChildSchema = string.Empty,
                    ChildTable = "Orders",
                    ChildColumn = "CustomerId",
                    DeleteAction = "NO ACTION",
                    UpdateAction = "NO ACTION",
                    IsEnabled = true,
                    IsTrusted = true,
                    IsIndexed = true,
                    Cardinality = "Many-to-One"
                }
            ]
        };

        var result = _service.GenerateExcelReport(model, "Server", "Database");

        Assert.IsTrue(result.Content.Length > 0);
    }

    [TestMethod]
    public void GenerateExcelReport_SanitizesFileName_ForInvalidCharacters()
    {
        var model = new RelationshipBrowserViewModel
        {
            Relationships = []
        };

        var result = _service.GenerateExcelReport(model, "C:\\Temp\\Access:Server", "Db/Name");

        foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
        {
            Assert.IsFalse(result.FileName.Contains(invalidCharacter));
        }

        StringAssert.StartsWith(result.FileName, "C-Temp-Access-Server_Db_Name_Relationships_");
        StringAssert.EndsWith(result.FileName, ".xlsx");
    }

    [TestMethod]
    public void GenerateExcelReport_OmitsAccessFilePath_FromDownloadName()
    {
        var model = new RelationshipBrowserViewModel
        {
            Relationships = []
        };

        var result = _service.GenerateExcelReport(
            model,
            "C:\\Users\\Mark\\repo\\DatabaseProfiler.App\\App_Data\\AccessUploads\\0123456789abcdef0123456789abcdef_Northwind.accdb",
            "Northwind");

        Assert.IsFalse(result.FileName.Contains("AccessUploads", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(result.FileName.Contains(".accdb", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(result.FileName.Length < 100);
    }
}
