using System.Reflection;
using DatabaseProfiler.App.Models.Reporting;
using DatabaseProfiler.App.Services.Reporting;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class TableReportHyperlinkTests
{
    [TestMethod]
    public void CreateWorkbook_UsesInternalHyperlinks_ForSchemaAndSchemaLessTableNames()
    {
        var report = new TableReportModel
        {
            DatabaseName = "TestDatabase",
            IncludeProfileInfo = false,
            IncludeTableDetailSheets = true,
            GeneratedOnUtc = DateTimeOffset.UtcNow,
            EmptyTablesText = "None",
            LargestColumnTableName = "dbo.Customers",
            LargestColumnTableColumnCount = 3,
            LargestRowTableName = "dbo.Customers",
            LargestRowTableRowCount = 10,
            SmallestColumnTableName = "dbo.Customers",
            SmallestColumnTableColumnCount = 3,
            ServerName = "TestServer",
            Tables =
            [
                new TableReportTableModel
                {
                    SchemaName = "dbo",
                    TableName = "Customers",
                    ColumnCount = 3,
                    RowCount = 10,
                    HasPrimaryKey = true,
                    IncludeProfileInfo = false
                },
                new TableReportTableModel
                {
                    SchemaName = string.Empty,
                    TableName = "Orders",
                    ColumnCount = 2,
                    RowCount = 5,
                    HasPrimaryKey = true,
                    IncludeProfileInfo = false
                }
            ]
        };

        var createWorkbook = typeof(TableReportService).GetMethod(
            "CreateWorkbook",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(createWorkbook);

        var content = (byte[])createWorkbook.Invoke(null, [report])!;

        using var stream = new MemoryStream(content);
        using var document = SpreadsheetDocument.Open(stream, false);

        Assert.IsNotNull(document.WorkbookPart);
        var worksheetParts = document.WorkbookPart.WorksheetParts.ToArray();
        Assert.IsTrue(worksheetParts.Length >= 3);

        var summaryPart = worksheetParts[0];
        Assert.IsNotNull(summaryPart.Worksheet);
        var summaryHyperlinks = summaryPart.Worksheet.Descendants<Hyperlink>().ToArray();
        Assert.AreEqual(2, summaryHyperlinks.Length);
        Assert.IsTrue(summaryHyperlinks.All(link =>
            link.Location?.Value?.StartsWith("'", StringComparison.Ordinal) == true));
        Assert.IsTrue(summaryHyperlinks.All(link =>
            link.Reference?.Value?.StartsWith("F", StringComparison.Ordinal) == true));

        var detailHyperlinks = worksheetParts
            .Skip(1)
            .SelectMany(part => part.Worksheet.Descendants<Hyperlink>())
            .ToArray();

        Assert.IsTrue(detailHyperlinks.Length >= 2);
        Assert.IsTrue(detailHyperlinks.All(link =>
            link.Location?.Value == "'Summary'!A1"));
    }
}
