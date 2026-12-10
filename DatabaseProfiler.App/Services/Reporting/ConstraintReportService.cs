using System.Globalization;
using System.Xml;
using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Models.Reporting;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace DatabaseProfiler.App.Services.Reporting;

public sealed class ConstraintReportService
{
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // Style indices
    private const uint TitleStyleIndex = 1;
    private const uint HeaderStyleIndex = 2;
    private const uint BoldTextStyleIndex = 3;
    private const uint BandedRowStyleIndex = 4;

    public TableReportExportResult GenerateExcelReport(
        ConstraintBrowserViewModel viewModel,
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
        ConstraintBrowserViewModel viewModel,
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

            var primaryKeys = viewModel.Constraints.Where(c => c.Type == ConstraintType.PrimaryKey).ToList();
            var foreignKeys = viewModel.Constraints.Where(c => c.Type == ConstraintType.ForeignKey).ToList();
            var uniques = viewModel.Constraints.Where(c => c.Type == ConstraintType.Unique).ToList();
            var checks = viewModel.Constraints.Where(c => c.Type == ConstraintType.Check).ToList();
            var notNulls = viewModel.Constraints.Where(c => c.Type == ConstraintType.NotNull).ToList();

            uint sheetId = 1;

            if (primaryKeys.Any())
                AddConstraintSheet(workbookPart, sheets, primaryKeys, "Primary Keys", serverName, databaseName, sheetId++);

            if (foreignKeys.Any())
                AddConstraintSheet(workbookPart, sheets, foreignKeys, "Foreign Keys", serverName, databaseName, sheetId++);

            if (uniques.Any())
                AddConstraintSheet(workbookPart, sheets, uniques, "Unique", serverName, databaseName, sheetId++);

            if (checks.Any())
                AddConstraintSheet(workbookPart, sheets, checks, "Check", serverName, databaseName, sheetId++);

            if (notNulls.Any())
                AddConstraintSheet(workbookPart, sheets, notNulls, "Not Null", serverName, databaseName, sheetId++);

            if (!primaryKeys.Any() && !foreignKeys.Any() && !uniques.Any() && !checks.Any() && !notNulls.Any())
            {
                AddNoConstraintsSheet(workbookPart, sheets, serverName, databaseName);
            }

            workbookPart.Workbook.Save();
        }

        return stream.ToArray();
    }

    private static void AddConstraintSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        List<ConstraintModel> constraints,
        string sheetName,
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

        // Add title rows
        AppendTitleRow(sheetData, $"Constraints Report - {sheetName}", TitleStyleIndex);
        AppendTextRow(sheetData, BoldTextStyleIndex,
            "Server", serverName,
            "Database", databaseName,
            "Generated", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        // Add headers based on constraint type
        var constraintType = constraints.FirstOrDefault()?.Type ?? ConstraintType.PrimaryKey;
        AddHeaderRow(sheetData, constraintType);

        // Add data rows
        int rowIndex = 0;
        foreach (var constraint in constraints)
        {
            var styleIndex = rowIndex++ % 2 == 0 ? BandedRowStyleIndex : (uint?)null;
            AddConstraintRow(sheetData, constraint, styleIndex);
        }

        sheetPart.Worksheet.Append(sheetData);

        // Auto-size columns
        var columns = new Columns();
        var columnWidths = GetColumnWidths(constraintType);
        for (uint i = 0; i < columnWidths.Length; i++)
        {
            columns.Append(new Column { Min = i + 1, Max = i + 1, Width = columnWidths[i], CustomWidth = true });
        }
        sheetPart.Worksheet.InsertBefore(columns, sheetData);

        sheets.Append(new Sheet
        {
            Name = sheetName,
            SheetId = sheetId,
            Id = workbookPart.GetIdOfPart(sheetPart)
        });
    }

    private static void AddNoConstraintsSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        string serverName,
        string databaseName)
    {
        var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new SheetData();
        sheetPart.Worksheet = new Worksheet();

        AppendTitleRow(sheetData, "Constraints Report", TitleStyleIndex);
        AppendTextRow(sheetData, BoldTextStyleIndex,
            "Server", serverName,
            "Database", databaseName);
        AppendEmptyRow(sheetData);
        AppendTextRow(sheetData, null, "No constraints found.");

        sheetPart.Worksheet.Append(sheetData);

        sheets.Append(new Sheet
        {
            Name = "No Constraints",
            SheetId = 1,
            Id = workbookPart.GetIdOfPart(sheetPart)
        });
    }

    private static void AddHeaderRow(SheetData sheetData, ConstraintType constraintType)
    {
        string[] headers = constraintType switch
        {
            ConstraintType.ForeignKey => new[] { "Schema", "Table", "Constraint", "Ordered Key Columns", "Key Shape", "Ref Schema", "Ref Table", "Ref Columns", "Delete Action", "Enabled", "Validated" },
            ConstraintType.Check => new[] { "Schema", "Table", "Constraint", "Columns", "Check Expression", "Enabled", "Validated" },
            ConstraintType.NotNull => new[] { "Schema", "Table", "Constraint", "Columns", "Enabled", "Validated" },
            _ => new[] { "Schema", "Table", "Constraint", "Ordered Key Columns", "Key Shape", "Enabled", "Validated" }
        };

        AppendHeaderRow(sheetData, headers);
    }

    private static void AddConstraintRow(SheetData sheetData, ConstraintModel constraint, uint? styleIndex)
    {
        var row = new Row();

        switch (constraint.Type)
        {
            case ConstraintType.ForeignKey:
                row.Append(CreateTextCell(constraint.SchemaName ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.TableName, styleIndex));
                row.Append(CreateTextCell(constraint.Name, styleIndex));
                row.Append(CreateTextCell(constraint.Columns, styleIndex));
                row.Append(CreateTextCell(constraint.KeyShapeDisplay, styleIndex));
                row.Append(CreateTextCell(constraint.ReferencedSchema ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.ReferencedTable ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.ReferencedColumns ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.DeleteAction ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.IsEnabled ? "Yes" : "No", styleIndex));
                row.Append(CreateTextCell(constraint.IsValidated ? "Yes" : "No", styleIndex));
                break;

            case ConstraintType.Check:
                row.Append(CreateTextCell(constraint.SchemaName ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.TableName, styleIndex));
                row.Append(CreateTextCell(constraint.Name, styleIndex));
                row.Append(CreateTextCell(constraint.Columns, styleIndex));
                row.Append(CreateTextCell(constraint.CheckCondition ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.IsEnabled ? "Yes" : "No", styleIndex));
                row.Append(CreateTextCell(constraint.IsValidated ? "Yes" : "No", styleIndex));
                break;

            case ConstraintType.NotNull:
                row.Append(CreateTextCell(constraint.SchemaName ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.TableName, styleIndex));
                row.Append(CreateTextCell(constraint.Name, styleIndex));
                row.Append(CreateTextCell(constraint.Columns, styleIndex));
                row.Append(CreateTextCell(constraint.IsEnabled ? "Yes" : "No", styleIndex));
                row.Append(CreateTextCell(constraint.IsValidated ? "Yes" : "No", styleIndex));
                break;

            default:
                row.Append(CreateTextCell(constraint.SchemaName ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.TableName, styleIndex));
                row.Append(CreateTextCell(constraint.Name, styleIndex));
                row.Append(CreateTextCell(constraint.Columns, styleIndex));
                row.Append(CreateTextCell(constraint.KeyShapeDisplay, styleIndex));
                row.Append(CreateTextCell(constraint.IsEnabled ? "Yes" : "No", styleIndex));
                row.Append(CreateTextCell(constraint.IsValidated ? "Yes" : "No", styleIndex));
                break;
        }

        sheetData.Append(row);
    }

    private static double[] GetColumnWidths(ConstraintType constraintType)
    {
        return constraintType switch
        {
            ConstraintType.ForeignKey => new[] { 15.0, 20.0, 20.0, 25.0, 18.0, 15.0, 20.0, 25.0, 15.0, 10.0, 12.0 },
            ConstraintType.Check => new[] { 15.0, 20.0, 20.0, 25.0, 30.0, 10.0, 12.0 },
            ConstraintType.NotNull => new[] { 15.0, 20.0, 20.0, 25.0, 10.0, 12.0 },
            _ => new[] { 15.0, 20.0, 20.0, 25.0, 18.0, 10.0, 12.0 }
        };
    }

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

    private static void AppendTitleRow(SheetData sheetData, string text, uint? styleIndex)
    {
        var row = new Row();
        row.Append(CreateTextCell(text, styleIndex));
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

    private static string CreateFileName(string serverName, string databaseName)
    {
        return ExcelExportFileName.Create(
            serverName,
            databaseName,
            "Constraints");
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
