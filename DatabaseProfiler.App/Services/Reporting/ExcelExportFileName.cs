using System.Globalization;

namespace DatabaseProfiler.App.Services.Reporting;

public static class ExcelExportFileName
{
    public static string Create(
        string? serverName,
        string? databaseName,
        string reportKind,
        DateTimeOffset? timestampUtc = null)
    {
        var sourceName = GetSourceName(serverName);
        var database = Sanitize(databaseName, "Database");
        var kind = Sanitize(reportKind, "Report");
        var timestamp = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime()
            .ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

        return $"{sourceName}_{database}_{kind}_{timestamp}.xlsx";
    }

    private static string GetSourceName(string? serverName)
    {
        if (string.IsNullOrWhiteSpace(serverName))
        {
            return "Server";
        }

        var normalized = serverName.Trim();
        if (IsAccessFilePath(normalized))
        {
            var fileName = Path.GetFileName(normalized);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                normalized = RemoveGeneratedAccessPrefix(fileName);
                normalized = RemoveAccessExtension(normalized);
            }
        }
        else
        {
            normalized = normalized
                .Replace("\\", "-")
                .Replace('/', '-')
                .Replace(',', '-')
                .Replace(':', '-');

            while (normalized.Contains("--", StringComparison.Ordinal))
            {
                normalized = normalized.Replace("--", "-", StringComparison.Ordinal);
            }
        }

        return Sanitize(normalized, "Server");
    }

    private static bool IsAccessFilePath(string value)
    {
        return value.EndsWith(".mdb", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(".accdb", StringComparison.OrdinalIgnoreCase);
    }

    private static string RemoveAccessExtension(string fileName)
    {
        if (fileName.EndsWith(".accdb", StringComparison.OrdinalIgnoreCase))
        {
            return fileName[..^6];
        }

        if (fileName.EndsWith(".mdb", StringComparison.OrdinalIgnoreCase))
        {
            return fileName[..^4];
        }

        return fileName;
    }

    private static string RemoveGeneratedAccessPrefix(string fileName)
    {
        var separatorIndex = fileName.IndexOf('_');
        if (separatorIndex <= 0)
        {
            return fileName;
        }

        var prefix = fileName[..separatorIndex];
        if (prefix.Length == 32 && prefix.All(Uri.IsHexDigit))
        {
            return fileName[(separatorIndex + 1)..];
        }

        return fileName;
    }

    private static string Sanitize(string? value, string fallback)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

        foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
        {
            normalized = normalized.Replace(invalidCharacter, '_');
        }

        normalized = normalized.Replace("/", "-").Replace('\\', '-');
        normalized = normalized.Trim();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            return fallback;
        }

        return normalized.Length <= 80 ? normalized : normalized[..80];
    }
}
