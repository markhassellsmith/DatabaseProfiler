using System.Globalization;
using System.Xml;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Models.Reporting;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace DatabaseProfiler.App.Services.Reporting;

public sealed class RelationshipReportService
{
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // Style indices (matching TableReportService pattern)
    private const uint TitleStyleIndex = 1;
    private const uint HeaderStyleIndex = 2;
    private const uint BoldTextStyleIndex = 3;
    private const uint BandedRowStyleIndex = 4;

    public TableReportExportResult GenerateExcelReport(
        RelationshipBrowserViewModel viewModel,
        string serverName,
        string databaseName)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        var bytes = CreateWorkbook(viewModel, serverName, databaseName);
        var fileName = CreateFileName(serverName, databaseName);

        ExportArtifactValidator.Validate(bytes, ContentType, fileName, ContentType);
        ExportArtifactValidator.ValidateXlsx(bytes);
        return new TableReportExportResult(bytes, ContentType, fileName);
    }

    private static byte[] CreateWorkbook(
        RelationshipBrowserViewModel viewModel,
        string serverName,
        string databaseName)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            CreateStylesheet(workbookPart);

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());

            var explicitRelationships = viewModel.Relationships
                .Where(r => r.Type == RelationshipType.Explicit)
                .ToList();

            var suggestedRelationships = viewModel.Relationships
                .Where(r => r.Type == RelationshipType.Suggested)
                .ToList();

            // Add Explicit FKs sheet
            if (explicitRelationships.Any())
            {
                AddExplicitFKsSheet(workbookPart, sheets, explicitRelationships, serverName, databaseName, 1u);
            }

            // Add Suggested Relationships sheet
            if (suggestedRelationships.Any())
            {
                var sheetId = explicitRelationships.Any() ? 2u : 1u;
                AddSuggestedSheet(workbookPart, sheets, suggestedRelationships, serverName, databaseName, sheetId);
            }

            if (!explicitRelationships.Any() && !suggestedRelationships.Any())
            {
                AddNoRelationshipsSheet(workbookPart, sheets, serverName, databaseName, 1u);
            }

            workbookPart.Workbook.Save();
        }

        return stream.ToArray();
    }

    private static void AddExplicitFKsSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        List<RelationshipModel> relationships,
        string serverName,
        string databaseName,
        uint sheetId)
    {
        var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        sheetPart.Worksheet = new Worksheet();

        // Freeze header row
        var sheetViews = new SheetViews();
        var sheetView = new SheetView { WorkbookViewId = 0U };
        sheetView.Append(new Pane
        {
            State = PaneStateValues.Frozen,
            TopLeftCell = "A4",
            VerticalSplit = 3U,
            ActivePane = PaneValues.BottomLeft
        });
        sheetView.Append(new Selection { Pane = PaneValues.BottomLeft });
        sheetViews.Append(sheetView);
        sheetPart.Worksheet.Append(sheetViews);
        sheetPart.Worksheet.Append(sheetData);

        // Add title and metadata
        AppendTitleRow(sheetData, 10U, "Explicit Foreign Key Relationships", TitleStyleIndex);
        AppendTextRow(sheetData, BoldTextStyleIndex, 
            "Server", serverName, 
            "Database", databaseName, 
            "Generated", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        // Add header row
        AppendHeaderRow(sheetData,
            "Parent Table",
            "Parent Column",
            "Child Table",
            "Child Column",
            "Cardinality",
            "Constraint Name",
            "Delete Action",
            "Update Action",
            "Enabled",
            "Trusted",
            "Indexed");

        // Add data rows
        var rowIndex = 0;
        foreach (var rel in relationships)
        {
            var styleIndex = rowIndex++ % 2 == 0 ? BandedRowStyleIndex : (uint?)null;
            var row = new Row();

            row.Append(CreateTextCell(rel.ParentTableDisplay, styleIndex));
            row.Append(CreateTextCell(rel.ParentColumn, styleIndex));
            row.Append(CreateTextCell(rel.ChildTableDisplay, styleIndex));
            row.Append(CreateTextCell(rel.ChildColumn, styleIndex));
            row.Append(CreateTextCell(rel.Cardinality ?? "", styleIndex));
            row.Append(CreateTextCell(rel.ConstraintName ?? "", styleIndex));
            row.Append(CreateTextCell(rel.DeleteAction ?? "", styleIndex));
            row.Append(CreateTextCell(rel.UpdateAction ?? "", styleIndex));
            row.Append(CreateTextCell(rel.IsEnabled ? "Yes" : "No", styleIndex));
            row.Append(CreateTextCell(rel.IsTrusted ? "Yes" : "No", styleIndex));
            row.Append(CreateTextCell(rel.IsIndexed ? "Yes" : "No", styleIndex));

            sheetData.Append(row);
        }

        // Set column widths
        var columns = new Columns();
        columns.Append(new Column { Min = 1, Max = 1, Width = 25, CustomWidth = true }); // Parent Table
        columns.Append(new Column { Min = 2, Max = 2, Width = 20, CustomWidth = true }); // Parent Column
        columns.Append(new Column { Min = 3, Max = 3, Width = 25, CustomWidth = true }); // Child Table
        columns.Append(new Column { Min = 4, Max = 4, Width = 20, CustomWidth = true }); // Child Column
        columns.Append(new Column { Min = 5, Max = 5, Width = 15, CustomWidth = true }); // Cardinality
        columns.Append(new Column { Min = 6, Max = 6, Width = 30, CustomWidth = true }); // Constraint
        columns.Append(new Column { Min = 7, Max = 7, Width = 15, CustomWidth = true }); // Delete
        columns.Append(new Column { Min = 8, Max = 8, Width = 15, CustomWidth = true }); // Update
        columns.Append(new Column { Min = 9, Max = 9, Width = 10, CustomWidth = true }); // Enabled
        columns.Append(new Column { Min = 10, Max = 10, Width = 10, CustomWidth = true }); // Trusted
        columns.Append(new Column { Min = 11, Max = 11, Width = 10, CustomWidth = true }); // Indexed
        sheetPart.Worksheet.InsertBefore(columns, sheetData);

        var sheet = new Sheet
        {
            Id = workbookPart.GetIdOfPart(sheetPart),
            SheetId = sheetId,
            Name = "Explicit FKs"
        };
        sheets.Append(sheet);
    }

    private static void AddSuggestedSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        List<RelationshipModel> relationships,
        string serverName,
        string databaseName,
        uint sheetId)
    {
        var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        sheetPart.Worksheet = new Worksheet();

        // Freeze header row
        var sheetViews = new SheetViews();
        var sheetView = new SheetView { WorkbookViewId = 0U };
        sheetView.Append(new Pane
        {
            State = PaneStateValues.Frozen,
            TopLeftCell = "A8",
            VerticalSplit = 7U,
            ActivePane = PaneValues.BottomLeft
        });
        sheetView.Append(new Selection { Pane = PaneValues.BottomLeft });
        sheetViews.Append(sheetView);
        sheetPart.Worksheet.Append(sheetViews);
        sheetPart.Worksheet.Append(sheetData);

        // Add title and metadata
        AppendTitleRow(sheetData, 6U, "Suggested Relationships", TitleStyleIndex);
        AppendTextRow(sheetData, BoldTextStyleIndex,
            "Server", serverName,
            "Database", databaseName,
            "Generated", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        AppendEmptyRow(sheetData);

        // Add confidence level explanation
        AppendTextRow(sheetData, BoldTextStyleIndex, "Confidence Levels:");
        AppendTextRow(sheetData, null, 
            "• High", "Exact table name match (e.g., CustomerID → Customer.ID or Customer.CustomerID)");
        AppendTextRow(sheetData, null,
            "• Medium", "Partial name match - column contains table name and ends with ID");
        AppendEmptyRow(sheetData);

        // Add header row
        AppendHeaderRow(sheetData,
            "Parent Table",
            "Parent Column",
            "Child Table",
            "Child Column",
            "Confidence");

        // Add data rows
        var rowIndex = 0;
        foreach (var rel in relationships)
        {
            var styleIndex = rowIndex++ % 2 == 0 ? BandedRowStyleIndex : (uint?)null;
            var row = new Row();

            row.Append(CreateTextCell(rel.ParentTableDisplay, styleIndex));
            row.Append(CreateTextCell(rel.ParentColumn, styleIndex));
            row.Append(CreateTextCell(rel.ChildTableDisplay, styleIndex));
            row.Append(CreateTextCell(rel.ChildColumn, styleIndex));
            row.Append(CreateTextCell(rel.ConfidenceDisplay, styleIndex));

            sheetData.Append(row);
        }

        // Set column widths
        var columns = new Columns();
        columns.Append(new Column { Min = 1, Max = 1, Width = 25, CustomWidth = true }); // Parent Table
        columns.Append(new Column { Min = 2, Max = 2, Width = 20, CustomWidth = true }); // Parent Column
        columns.Append(new Column { Min = 3, Max = 3, Width = 25, CustomWidth = true }); // Child Table
        columns.Append(new Column { Min = 4, Max = 4, Width = 20, CustomWidth = true }); // Child Column
        columns.Append(new Column { Min = 5, Max = 5, Width = 15, CustomWidth = true }); // Confidence
        sheetPart.Worksheet.InsertBefore(columns, sheetData);

        var sheet = new Sheet
        {
            Id = workbookPart.GetIdOfPart(sheetPart),
            SheetId = sheetId,
            Name = "Suggested"
        };
        sheets.Append(sheet);
    }

    private static void AddNoRelationshipsSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        string serverName,
        string databaseName,
        uint sheetId)
    {
        var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        sheetPart.Worksheet = new Worksheet(sheetData);

        AppendTitleRow(sheetData, 1U, "Relationships", TitleStyleIndex);
        AppendTextRow(sheetData, BoldTextStyleIndex,
            "Server", serverName,
            "Database", databaseName,
            "Generated", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        AppendEmptyRow(sheetData);
        AppendTextRow(sheetData, null, "No relationships matched the selected filters.");

        var columns = new Columns();
        columns.Append(new Column { Min = 1, Max = 1, Width = 60, CustomWidth = true });
        sheetPart.Worksheet.InsertBefore(columns, sheetData);

        var sheet = new Sheet
        {
            Id = workbookPart.GetIdOfPart(sheetPart),
            SheetId = sheetId,
            Name = "Relationships"
        };
        sheets.Append(sheet);
    }

    private static string CreateFileName(string serverName, string databaseName)
    {
        return ExcelExportFileName.Create(
            serverName,
            databaseName,
            "Relationships");
    }

    // Helper methods (matching TableReportService pattern)
    private static void CreateStylesheet(WorkbookPart workbookPart)
    {
        var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = new Stylesheet();

        // Fonts
        var fonts = new Fonts { Count = 4 };
        fonts.Append(new Font(new FontName { Val = "Calibri" }, new FontSize { Val = 10 }, new Color { Rgb = ExcelStylePalette.TextDark }));
        fonts.Append(new Font(new Bold(), new FontName { Val = "Calibri" }, new FontSize { Val = 16 }, new Color { Rgb = ExcelStylePalette.White }));
        fonts.Append(new Font(new Bold(), new FontName { Val = "Calibri" }, new FontSize { Val = 11 }, new Color { Rgb = ExcelStylePalette.White }));
        fonts.Append(new Font(new Bold(), new FontName { Val = "Calibri" }, new FontSize { Val = 10 }, new Color { Rgb = ExcelStylePalette.TextDark }));

        // Fills
        var fills = new Fills { Count = 5 };
        fills.Append(new Fill(new PatternFill { PatternType = PatternValues.None }));
        fills.Append(new Fill(new PatternFill { PatternType = PatternValues.Gray125 }));
        fills.Append(new Fill(new PatternFill(
            new ForegroundColor { Rgb = ExcelStylePalette.HeaderBlue },
            new BackgroundColor { Indexed = 64 }) { PatternType = PatternValues.Solid }));
        fills.Append(new Fill(new PatternFill(
            new ForegroundColor { Rgb = ExcelStylePalette.DarkNavy },
            new BackgroundColor { Indexed = 64 }) { PatternType = PatternValues.Solid }));
        fills.Append(new Fill(new PatternFill(
            new ForegroundColor { Rgb = ExcelStylePalette.LightBand },
            new BackgroundColor { Indexed = 64 }) { PatternType = PatternValues.Solid }));

        // Borders
        var borders = new Borders { Count = 2 };
        borders.Append(new Border());
        borders.Append(new Border
        {
            LeftBorder = new LeftBorder(new Color { Rgb = ExcelStylePalette.BorderGray }) { Style = BorderStyleValues.Thin },
            RightBorder = new RightBorder(new Color { Rgb = ExcelStylePalette.BorderGray }) { Style = BorderStyleValues.Thin },
            TopBorder = new TopBorder(new Color { Rgb = ExcelStylePalette.BorderGray }) { Style = BorderStyleValues.Thin },
            BottomBorder = new BottomBorder(new Color { Rgb = ExcelStylePalette.BorderGray }) { Style = BorderStyleValues.Thin }
        });

        // Cell formats
        var cellFormats = new CellFormats { Count = 5 };
        cellFormats.Append(new CellFormat());
        cellFormats.Append(new CellFormat { FontId = 1, FillId = 3, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true, ApplyAlignment = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center } });
        cellFormats.Append(new CellFormat { FontId = 2, FillId = 2, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true, ApplyAlignment = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center, WrapText = true } });
        cellFormats.Append(new CellFormat { FontId = 3, BorderId = 1, ApplyFont = true, ApplyBorder = true });
        cellFormats.Append(new CellFormat { FontId = 0, FillId = 4, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true });

        stylesPart.Stylesheet.Fonts = fonts;
        stylesPart.Stylesheet.Fills = fills;
        stylesPart.Stylesheet.Borders = borders;
        stylesPart.Stylesheet.CellFormats = cellFormats;
    }

    private static void AppendTitleRow(SheetData sheetData, uint colSpan, string text, uint? styleIndex)
    {
        var row = new Row();
        var cell = CreateTextCell(text, styleIndex);
        row.Append(cell);
        sheetData.Append(row);
    }

    private static void AppendTextRow(SheetData sheetData, uint? styleIndex, params string[] values)
    {
        var row = new Row();
        foreach (var value in values)
        {
            row.Append(CreateTextCell(value, styleIndex));
        }
        sheetData.Append(row);
    }

    private static void AppendHeaderRow(SheetData sheetData, params string[] headers)
    {
        var row = new Row();
        foreach (var header in headers)
        {
            row.Append(CreateTextCell(header, HeaderStyleIndex));
        }
        sheetData.Append(row);
    }

    private static void AppendEmptyRow(SheetData sheetData)
    {
        sheetData.Append(new Row());
    }

    private static Cell CreateTextCell(string text, uint? styleIndex)
    {
        var cell = new Cell
        {
            DataType = CellValues.InlineString,
            InlineString = new InlineString(new Text(SanitizeCellText(text)))
        };

        if (styleIndex.HasValue)
        {
            cell.StyleIndex = styleIndex.Value;
        }

        return cell;
    }

    private static string SanitizeCellText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sanitized = value.Where(XmlConvert.IsXmlChar).ToArray();
        return new string(sanitized);
    }
}
