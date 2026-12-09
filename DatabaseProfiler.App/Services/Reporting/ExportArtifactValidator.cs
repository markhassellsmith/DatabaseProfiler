namespace DatabaseProfiler.App.Services.Reporting;

public static class ExportArtifactValidator
{
    public static void Validate(byte[]? content, string? contentType, string? fileName, string expectedContentType)
    {
        if (content is null || content.Length == 0)
        {
            throw new InvalidOperationException("Export generation produced an empty file.");
        }

        if (!string.Equals(contentType, expectedContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Export produced an unexpected content type '{contentType}'.");
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidOperationException("Export generation did not produce a file name.");
        }

        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException("Export generation produced an invalid file name.");
        }
    }

    public static void ValidateZip(byte[] content)
    {
        if (content.Length < 4 || content[0] != 0x50 || content[1] != 0x4B)
        {
            throw new InvalidOperationException("Export generation produced an invalid ZIP file.");
        }
    }

    public static void ValidateXlsx(byte[] content)
    {
        if (content.Length < 4 || content[0] != 0x50 || content[1] != 0x4B)
        {
            throw new InvalidOperationException("Export generation produced an invalid XLSX file.");
        }
    }

    public static void ValidateFile(string filePath, int maxArtifactBytes, string expectedContentType)
    {
        if (!File.Exists(filePath))
        {
            throw new InvalidOperationException("Export artifact was not found.");
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length <= 0)
        {
            throw new InvalidOperationException("Export artifact is empty.");
        }

        if (fileInfo.Length > maxArtifactBytes)
        {
            throw new InvalidOperationException($"Export artifact exceeds the maximum allowed size of {maxArtifactBytes} bytes.");
        }

        _ = expectedContentType;
    }
}
