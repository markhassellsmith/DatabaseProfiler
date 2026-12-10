using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace DatabaseProfiler.App.Services.Connections;

public sealed class SessionUploadStore : BackgroundService
{
    private static readonly string[] UploadDirectoryNames = ["AccessUploads", "SqliteUploads"];
    private readonly ConcurrentDictionary<string, UploadEntry> _uploads = new(StringComparer.Ordinal);
    private readonly string _uploadRootPath;
    private readonly TimeSpan _idleTimeout;
    private readonly ILogger<SessionUploadStore> _logger;

    public SessionUploadStore(IWebHostEnvironment environment, ILogger<SessionUploadStore> logger)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);

        _uploadRootPath = Path.Combine(environment.ContentRootPath, "App_Data");
        _idleTimeout = TimeSpan.FromMinutes(20);
        _logger = logger;
        DeleteOrphanedUploads();
    }

    public async Task<string> SaveAsync(string sessionId, IFormFile file, string directoryName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new InvalidOperationException("A browser session is required for file uploads.");
        }

        if (!UploadDirectoryNames.Contains(directoryName, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The upload directory is not supported.");
        }

        var fileName = Path.GetFileName(file.FileName);
        var uploadDirectory = Path.Combine(_uploadRootPath, directoryName);
        Directory.CreateDirectory(uploadDirectory);

        var savedPath = Path.Combine(uploadDirectory, $"{Guid.NewGuid():N}_{fileName}");
        await using var targetStream = new FileStream(savedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await file.CopyToAsync(targetStream, cancellationToken);
        _uploads[savedPath] = new UploadEntry(sessionId, DateTimeOffset.UtcNow);
        return savedPath;
    }

    public void Delete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        TryDeleteFile(path);
        _uploads.TryRemove(path, out _);
    }

    public void TouchSession(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        var touchedAt = DateTimeOffset.UtcNow;
        foreach (var upload in _uploads.Where(item => string.Equals(item.Value.SessionId, sessionId, StringComparison.Ordinal)))
        {
            _uploads.TryUpdate(upload.Key, new UploadEntry(sessionId, touchedAt), upload.Value);
        }
    }

    public void KeepOnlyForSession(string sessionId, string? pathToKeep)
    {
        foreach (var upload in _uploads.Where(item => string.Equals(item.Value.SessionId, sessionId, StringComparison.Ordinal)))
        {
            if (string.Equals(upload.Key, pathToKeep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            TryDeleteFile(upload.Key);
            _uploads.TryRemove(upload.Key, out _);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                DeleteExpiredUploads(DateTimeOffset.UtcNow - _idleTimeout);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            DeleteAllUploads();
        }
    }

    private void DeleteExpiredUploads(DateTimeOffset cutoffUtc)
    {
        foreach (var upload in _uploads.Where(item => item.Value.LastAccessedUtc < cutoffUtc))
        {
            TryDeleteFile(upload.Key);
            _uploads.TryRemove(upload.Key, out _);
        }
    }

    private void DeleteAllUploads()
    {
        foreach (var path in _uploads.Keys.ToArray())
        {
            TryDeleteFile(path);
            _uploads.TryRemove(path, out _);
        }
    }

    private void DeleteOrphanedUploads()
    {
        foreach (var directoryName in UploadDirectoryNames)
        {
            var uploadDirectory = Path.Combine(_uploadRootPath, directoryName);
            if (!Directory.Exists(uploadDirectory))
            {
                continue;
            }

            foreach (var filePath in Directory.EnumerateFiles(uploadDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                TryDeleteFile(filePath);
            }
        }
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not remove expired database upload '{UploadPath}'.", path);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Could not remove expired database upload '{UploadPath}'.", path);
        }
    }

    private sealed record UploadEntry(string SessionId, DateTimeOffset LastAccessedUtc);
}
