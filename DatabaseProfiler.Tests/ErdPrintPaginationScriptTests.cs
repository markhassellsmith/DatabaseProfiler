using System.Text.Json;
using Jint;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ErdPrintPaginationScriptTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [TestMethod]
    public void GetPrintPageMetrics_A4LandscapeAt100Percent_ReturnsExpectedDimensions()
    {
        var engine = CreateEngine();

        var result = engine.Invoke("__dpGetMetrics", "A4", "landscape", 1).AsString();
        using var document = JsonDocument.Parse(result);

        var usableWidth = document.RootElement.GetProperty("usableWidthPx").GetDouble();
        var usableHeight = document.RootElement.GetProperty("usableHeightPx").GetDouble();
        var scale = document.RootElement.GetProperty("scale").GetDouble();

        Assert.AreEqual(1045.44, usableWidth, 0.01);
        Assert.AreEqual(717.12, usableHeight, 0.01);
        Assert.AreEqual(1d, scale, 0.0001);
    }

    [TestMethod]
    public void GetPrintPageMetrics_ClampsScaleIntoSupportedRange()
    {
        var engine = CreateEngine();

        var lowScaleResult = engine.Invoke("__dpGetMetrics", "Letter", "portrait", 0.2).AsString();
        var highScaleResult = engine.Invoke("__dpGetMetrics", "Letter", "portrait", 5).AsString();

        using var lowDocument = JsonDocument.Parse(lowScaleResult);
        using var highDocument = JsonDocument.Parse(highScaleResult);

        Assert.AreEqual(739.2, lowDocument.RootElement.GetProperty("usableWidthPx").GetDouble(), 0.01);
        Assert.AreEqual(979.2, lowDocument.RootElement.GetProperty("usableHeightPx").GetDouble(), 0.01);
        Assert.AreEqual(0.5d, lowDocument.RootElement.GetProperty("scale").GetDouble(), 0.0001);
        Assert.AreEqual(1d, highDocument.RootElement.GetProperty("scale").GetDouble(), 0.0001);
    }

    [TestMethod]
    public void PlanSlices_AvoidsSplittingObjectIntervals_AndHonorsScale()
    {
        var engine = CreateEngine();

        var bounds = new[]
        {
            new { top = 1600d, bottom = 1700d },
            new { top = 3200d, bottom = 3360d },
            new { top = 4860d, bottom = 5000d }
        };

        var metricsAt100 = DeserializeMetrics(engine.Invoke("__dpGetMetrics", "A4", "landscape", 1).AsString());
        var metricsAt70 = DeserializeMetrics(engine.Invoke("__dpGetMetrics", "A4", "landscape", 0.7).AsString());

        var slicesAt100 = InvokePlanSlices(engine, 2400, 5200, bounds, metricsAt100);
        var slicesAt70 = InvokePlanSlices(engine, 2400, 5200, bounds, metricsAt70);

        Assert.IsTrue(slicesAt100.Count >= 3);
        Assert.IsTrue(slicesAt70.Count < slicesAt100.Count);

        var intervals = bounds.Select(item => (item.top, item.bottom)).ToArray();
        foreach (var boundary in slicesAt100.Take(slicesAt100.Count - 1).Select(item => item.End))
        {
            Assert.IsFalse(intervals.Any(interval => boundary > interval.top && boundary < interval.bottom));
        }
    }

    private static Engine CreateEngine()
    {
        var scriptPath = ResolveScriptPath();
        var script = File.ReadAllText(scriptPath);

        var engine = new Engine();
        engine.Execute("var window = globalThis;");
        engine.Execute(script);
        engine.Execute("function __dpGetMetrics(size, orientation, scale) { return JSON.stringify(window.dpErdPrintPagination.getPrintPageMetrics(size, orientation, scale)); }");
        engine.Execute("function __dpPlanSlices(width, height, bounds, metrics) { return JSON.stringify(window.dpErdPrintPagination.planSlices(width, height, bounds, metrics)); }");
        return engine;
    }

    private static string ResolveScriptPath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "DatabaseProfiler.App", "wwwroot", "js", "erd-print-pagination.js");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException("Unable to locate erd-print-pagination.js from test base directory.");
    }

    private static PrintMetrics DeserializeMetrics(string json)
    {
        return JsonSerializer.Deserialize<PrintMetrics>(json, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize print metrics.");
    }

    private static List<PrintSlice> InvokePlanSlices(Engine engine, double width, double height, object bounds, PrintMetrics metrics)
    {
        var boundsJson = JsonSerializer.Serialize(bounds);
        var metricsJson = JsonSerializer.Serialize(new
        {
            usableWidthPx = metrics.UsableWidthPx,
            usableHeightPx = metrics.UsableHeightPx,
            scale = metrics.Scale
        });
        var expression = FormattableString.Invariant(
            $"__dpPlanSlices({width}, {height}, {boundsJson}, {metricsJson})");

        var result = engine.Evaluate(expression).AsString();
        return JsonSerializer.Deserialize<List<PrintSlice>>(result, JsonOptions) ?? [];
    }

    private sealed class PrintMetrics
    {
        public double UsableWidthPx { get; set; }

        public double UsableHeightPx { get; set; }

        public double Scale { get; set; }
    }

    private sealed class PrintSlice
    {
        public double Start { get; set; }

        public double End { get; set; }
    }
}
