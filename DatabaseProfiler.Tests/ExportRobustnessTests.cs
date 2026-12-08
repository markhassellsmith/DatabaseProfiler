using DatabaseProfiler.App.Services.Reporting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ExportRobustnessTests
{
    [TestMethod]
    public void Validate_RejectsEmptyArtifact()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ExportArtifactValidator.Validate([], "application/zip", "export.zip", "application/zip"));
    }

    [TestMethod]
    public void ValidateXlsx_RejectsNonZipContent()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ExportArtifactValidator.ValidateXlsx([0x00, 0x01, 0x02, 0x03]));
    }

    [TestMethod]
    public void ValidateZip_RejectsNonZipContent()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ExportArtifactValidator.ValidateZip([0x00, 0x01, 0x02, 0x03]));
    }

    [TestMethod]
    public void Validate_AcceptsMatchingZipArtifact()
    {
        ExportArtifactValidator.Validate([0x50, 0x4B, 0x03, 0x04], "application/zip", "export.zip", "application/zip");
    }

    [TestMethod]
    public void Validate_AcceptsMatchingXlsxArtifact()
    {
        ExportArtifactValidator.Validate([0x50, 0x4B, 0x03, 0x04], "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "report.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        ExportArtifactValidator.ValidateXlsx([0x50, 0x4B, 0x03, 0x04]);
    }
}
