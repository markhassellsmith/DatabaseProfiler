using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace DatabaseProfiler.App.Services.Connections;

public sealed class SavedConnectionStore : ISavedConnectionStore
{
    private const string ProtectionPurpose = "DatabaseProfiler.SavedConnections.v1";
    private const string ProfileFileExtension = ".dbpc";
    private const string DpapiEnvelopePrefix = "dpapi-user:";
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("DatabaseProfiler.SavedConnections.Dpapi.v1");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly IDataProtector _protector;
    private readonly string _profilesDirectoryPath;
    private readonly object _sync = new();

    public SavedConnectionStore(IDataProtectionProvider dataProtectionProvider, IOptions<SavedConnectionsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(options);

        _protector = dataProtectionProvider.CreateProtector(ProtectionPurpose);
        _profilesDirectoryPath = options.Value.ProfilesDirectoryPath;

        if (string.IsNullOrWhiteSpace(_profilesDirectoryPath))
        {
            throw new InvalidOperationException("Saved connection storage directory is not configured.");
        }

        Directory.CreateDirectory(_profilesDirectoryPath);
    }

    public IReadOnlyList<SavedConnectionProfile> ListProfiles(string userScopeId)
    {
        lock (_sync)
        {
            var userProfilesDirectoryPath = ResolveScopeDirectoryPath(userScopeId);
            var entries = LoadAllEntries(userProfilesDirectoryPath);
            return entries
                .Select(item => new SavedConnectionProfile
                {
                    Id = item.Profile.Id,
                    Name = item.Profile.Name,
                    CreatedOnUtc = item.Profile.CreatedOnUtc,
                    UpdatedOnUtc = item.Profile.UpdatedOnUtc
                })
                .OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(profile => profile.CreatedOnUtc)
                .ToArray();
        }
    }

    public SavedConnectionPayload LoadPayload(string userScopeId, string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            throw new InvalidOperationException("A saved connection profile ID is required.");
        }

        lock (_sync)
        {
            var userProfilesDirectoryPath = ResolveScopeDirectoryPath(userScopeId);
            var entry = LoadAllEntries(userProfilesDirectoryPath).FirstOrDefault(item => string.Equals(item.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (entry.Profile is null)
            {
                throw new InvalidOperationException($"Saved connection profile '{profileId}' was not found.");
            }

            return entry.Profile.Payload;
        }
    }

    public SavedConnectionProfile SaveNewProfile(string userScopeId, string name, SavedConnectionPayload payload)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("A saved connection profile name is required.");
        }

        ArgumentNullException.ThrowIfNull(payload);

        lock (_sync)
        {
            var userProfilesDirectoryPath = ResolveScopeDirectoryPath(userScopeId);
            var trimmedName = name.Trim();
            var entries = LoadAllEntries(userProfilesDirectoryPath);

            if (entries.Any(item => string.Equals(item.Profile.Name, trimmedName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"A saved connection profile named '{trimmedName}' already exists.");
            }

            var now = DateTimeOffset.UtcNow;
            var storedProfile = new StoredSavedConnectionProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = trimmedName,
                CreatedOnUtc = now,
                UpdatedOnUtc = now,
                Payload = payload
            };

            var filePath = GetUniqueEncryptedFilePath(userProfilesDirectoryPath, storedProfile.Id);
            SaveEntryFile(filePath, storedProfile);

            return new SavedConnectionProfile
            {
                Id = storedProfile.Id,
                Name = storedProfile.Name,
                CreatedOnUtc = storedProfile.CreatedOnUtc,
                UpdatedOnUtc = storedProfile.UpdatedOnUtc
            };
        }
    }

    public SavedConnectionProfile UpdateProfile(string userScopeId, string profileId, string name, SavedConnectionPayload payload)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            throw new InvalidOperationException("A saved connection profile ID is required.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("A saved connection profile name is required.");
        }

        ArgumentNullException.ThrowIfNull(payload);

        lock (_sync)
        {
            var userProfilesDirectoryPath = ResolveScopeDirectoryPath(userScopeId);
            var trimmedName = name.Trim();
            var entries = LoadAllEntries(userProfilesDirectoryPath);
            var entry = entries.FirstOrDefault(item => string.Equals(item.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (entry.Profile is null || string.IsNullOrWhiteSpace(entry.FilePath))
            {
                throw new InvalidOperationException($"Saved connection profile '{profileId}' was not found.");
            }

            if (entries.Any(item => !string.Equals(item.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Profile.Name, trimmedName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"A saved connection profile named '{trimmedName}' already exists.");
            }

            var updatedProfile = new StoredSavedConnectionProfile
            {
                Id = entry.Profile.Id,
                Name = trimmedName,
                CreatedOnUtc = entry.Profile.CreatedOnUtc,
                UpdatedOnUtc = DateTimeOffset.UtcNow,
                Payload = payload
            };

            SaveEntryFile(entry.FilePath, updatedProfile);

            return new SavedConnectionProfile
            {
                Id = updatedProfile.Id,
                Name = updatedProfile.Name,
                CreatedOnUtc = updatedProfile.CreatedOnUtc,
                UpdatedOnUtc = updatedProfile.UpdatedOnUtc
            };
        }
    }

    public void DeleteProfile(string userScopeId, string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            throw new InvalidOperationException("A saved connection profile ID is required.");
        }

        lock (_sync)
        {
            var userProfilesDirectoryPath = ResolveScopeDirectoryPath(userScopeId);
            var entries = LoadAllEntries(userProfilesDirectoryPath);
            var entry = entries.FirstOrDefault(item => string.Equals(item.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (entry.Profile is null || string.IsNullOrWhiteSpace(entry.FilePath))
            {
                throw new InvalidOperationException($"Saved connection profile '{profileId}' was not found.");
            }

            File.Delete(entry.FilePath);
        }
    }

    private List<StoredProfileFileEntry> LoadAllEntries(string profilesDirectoryPath)
    {
        var entries = new List<StoredProfileFileEntry>();

        foreach (var filePath in Directory.EnumerateFiles(profilesDirectoryPath, $"*{ProfileFileExtension}", SearchOption.TopDirectoryOnly))
        {
            entries.Add(new StoredProfileFileEntry(LoadEntryFile(filePath), filePath));
        }

        return entries;
    }

    private StoredSavedConnectionProfile LoadEntryFile(string filePath)
    {
        var storedContent = File.ReadAllText(filePath);
        if (string.IsNullOrWhiteSpace(storedContent))
        {
            throw new InvalidOperationException($"Saved connection entry '{Path.GetFileName(filePath)}' is empty.");
        }

        string json;
        try
        {
            var protectedContent = UnwrapDpapiEnvelope(storedContent);
            json = _protector.Unprotect(protectedContent);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException($"Saved connection entry '{Path.GetFileName(filePath)}' could not be decrypted on this Windows user profile.", ex);
        }
        catch (PlatformNotSupportedException ex)
        {
            throw new InvalidOperationException("Saved connection decryption requires Windows Data Protection API (DPAPI).", ex);
        }

        try
        {
            var profile = JsonSerializer.Deserialize<StoredSavedConnectionProfile>(json, JsonOptions);
            if (profile is null)
            {
                throw new InvalidOperationException($"Saved connection entry '{Path.GetFileName(filePath)}' could not be read.");
            }

            return profile;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Saved connection entry '{Path.GetFileName(filePath)}' contains invalid data.", ex);
        }
    }

    private void SaveEntryFile(string filePath, StoredSavedConnectionProfile profile)
    {
        var json = JsonSerializer.Serialize(profile, JsonOptions);
        var protectedContent = _protector.Protect(json);
        var dpapiEnvelope = CreateDpapiEnvelope(protectedContent);
        var tempFilePath = filePath + ".tmp";

        File.WriteAllText(tempFilePath, dpapiEnvelope);

        if (File.Exists(filePath))
        {
            File.Replace(tempFilePath, filePath, null, true);
        }
        else
        {
            File.Move(tempFilePath, filePath);
        }
    }

    private string GetUniqueEncryptedFilePath(string profilesDirectoryPath, string profileId)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var filePath = Path.Combine(profilesDirectoryPath, BuildEncryptedFileName(profileId, attempt));
            if (!File.Exists(filePath))
            {
                return filePath;
            }
        }

        throw new InvalidOperationException("A unique encrypted file name could not be generated for the saved connection profile.");
    }

    private string ResolveScopeDirectoryPath(string userScopeId)
    {
        if (string.IsNullOrWhiteSpace(userScopeId))
        {
            throw new InvalidOperationException("A saved connection user scope ID is required.");
        }

        var normalizedScope = userScopeId.Trim();
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedScope));
        var scopeToken = Convert.ToHexString(hashBytes).ToLowerInvariant();

        var scopeDirectoryPath = Path.Combine(_profilesDirectoryPath, "users", scopeToken);
        Directory.CreateDirectory(scopeDirectoryPath);

        return scopeDirectoryPath;
    }

    private static string CreateDpapiEnvelope(string protectedContent)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(protectedContent);
            var protectedBytes = ProtectedData.Protect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);
            return DpapiEnvelopePrefix + Convert.ToBase64String(protectedBytes);
        }
        catch (PlatformNotSupportedException ex)
        {
            throw new InvalidOperationException("Saved connection encryption requires Windows Data Protection API (DPAPI).", ex);
        }
    }

    private static string UnwrapDpapiEnvelope(string storedContent)
    {
        if (!storedContent.StartsWith(DpapiEnvelopePrefix, StringComparison.Ordinal))
        {
            return storedContent;
        }

        var base64Payload = storedContent[DpapiEnvelopePrefix.Length..];

        byte[] protectedBytes;
        try
        {
            protectedBytes = Convert.FromBase64String(base64Payload);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Saved connection DPAPI envelope is invalid.", ex);
        }

        var unprotectedBytes = ProtectedData.Unprotect(protectedBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(unprotectedBytes);
    }

    private string BuildEncryptedFileName(string profileId, int attempt)
    {
        var protectedNameSeed = _protector.Protect($"{profileId}|{DateTimeOffset.UtcNow:O}|{attempt}");
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(protectedNameSeed));
        var fileToken = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return fileToken + ProfileFileExtension;
    }

    private sealed class StoredSavedConnectionProfile
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public DateTimeOffset CreatedOnUtc { get; set; }

        public DateTimeOffset UpdatedOnUtc { get; set; }

        public SavedConnectionPayload Payload { get; set; } = null!;
    }

    private readonly record struct StoredProfileFileEntry(StoredSavedConnectionProfile Profile, string FilePath);
}
