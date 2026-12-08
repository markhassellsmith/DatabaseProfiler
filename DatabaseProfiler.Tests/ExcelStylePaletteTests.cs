using DatabaseProfiler.App.Services.Reporting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ExcelStylePaletteTests
{
    [TestMethod]
    public void Palette_UsesHighContrastHeaderColors()
    {
        Assert.AreEqual("FF1F4E78", ExcelStylePalette.DarkNavy);
        Assert.AreEqual("FF4472C4", ExcelStylePalette.HeaderBlue);
        Assert.AreEqual("FFFFFFFF", ExcelStylePalette.White);
    }

    [TestMethod]
    public void Palette_UsesReadableLightBandingAndText()
    {
        Assert.AreEqual("FFF3F6FA", ExcelStylePalette.LightBand);
        Assert.AreEqual("FF1F2937", ExcelStylePalette.TextDark);
    }

    [TestMethod]
    public void Palette_UsesDistinctHyperlinkText()
    {
        Assert.AreEqual("FF0563C1", ExcelStylePalette.HyperlinkBlue);
    }
}
