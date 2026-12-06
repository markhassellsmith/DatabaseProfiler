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
    private const uint HeaderStyleIndex = 1;
    private const uint BoldTextStyleIndex = 2;
    private const uint BandedRowStyleIndex = 3;

    public TableReportExportResult GenerateExcelReport(
        ConstraintBrowserViewModel viewModel,
        string serverName,
        string databaseName)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        var bytes = CreateWorkbook(viewModel, serverName, databaseName);
        var fileName = CreateFileName(serverName, databaseName);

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
            ConstraintType.ForeignKey => new[] { "Schema", "Table", "Constraint", "Columns", "Ref Schema", "Ref Table", "Ref Columns", "Delete Action", "Enabled", "Validated" },
            ConstraintType.Check => new[] { "Schema", "Table", "Constraint", "Columns", "Check Expression", "Enabled", "Validated" },
            _ => new[] { "Schema", "Table", "Constraint", "Columns", "Enabled", "Validated" }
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

            default:
                row.Append(CreateTextCell(constraint.SchemaName ?? "-", styleIndex));
                row.Append(CreateTextCell(constraint.TableName, styleIndex));
                row.Append(CreateTextCell(constraint.Name, styleIndex));
                row.Append(CreateTextCell(constraint.Columns, styleIndex));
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
            ConstraintType.ForeignKey => new[] { 15.0, 20.0, 20.0, 25.0, 15.0, 20.0, 25.0, 15.0, 10.0, 12.0 },
            ConstraintType.Check => new[] { 15.0, 20.0, 20.0, 25.0, 30.0, 10.0, 12.0 },
            _ => new[] { 15.0, 20.0, 20.0, 25.0, 10.0, 12.0 }
        };
    }

    private static void CreateStylesheet(WorkbookPart workbookPart)
    {
        var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = new Stylesheet();

        // Fonts
        var fonts = new Fonts { Count = 3 };
        fonts.Append(new Font()); // 0 - Default
        fonts.Append(new Font(new Bold(), new FontSize { Val = 14 })); // 1 - Title
        fonts.Append(new Font(new Bold())); // 2 - Bold

        // Fills
        var fills = new Fills { Count = 3 };
        fills.Append(new Fill(new PatternFill { PatternType = PatternValues.None })); // 0 - Default
        fills.Append(new Fill(new PatternFill { PatternType = PatternValues.Gray125 })); // 1 - Gray
        fills.Append(new Fill(new PatternFill // 2 - Light blue for banding
        {
            PatternType = PatternValues.Solid,
            ForegroundColor = new ForegroundColor { Rgb = "FFE7F3FF" }
        }));

        // Borders
        var borders = new Borders { Count = 1 };
        borders.Append(new Border());

        // Cell formats
        var cellFormats = new CellFormats { Count = 4 };
        cellFormats.Append(new CellFormat()); // 0 - Default
        cellFormats.Append(new CellFormat { FontId = 1, ApplyFont = true }); // 1 - Title (bold, large)
        cellFormats.Append(new CellFormat { FontId = 2, ApplyFont = true }); // 2 - Bold text
        cellFormats.Append(new CellFormat { FillId = 2, ApplyFill = true }); // 3 - Banded row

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
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var sanitizedServer = SanitizeFileName(serverName ?? "Database");
        var sanitizedDatabase = SanitizeFileName(databaseName ?? "Database");

        return $"{sanitizedServer}_{sanitizedDatabase}_Constraints_{timestamp}.xlsx";
    }

    private static string SanitizeFileName(string value)
    {
        var normalizedValue = string.IsNullOrWhiteSpace(value) ? "Database" : value;

        foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
        {
            normalizedValue = normalizedValue.Replace(invalidCharacter, '_');
        }

        normalizedValue = normalizedValue.Trim();
        if (string.IsNullOrWhiteSpace(normalizedValue))
        {
            return "Database";
        }

        return normalizedValue.Length <= 80 ? normalizedValue : normalizedValue[..80];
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
