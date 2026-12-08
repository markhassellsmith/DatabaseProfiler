using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace DatabaseProfiler.App.Services.Reporting;

public sealed class ErdLayoutStore : IErdLayoutStore
{
    private const string ProtectionPurpose = "DatabaseProfiler.ErdLayout.v1";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly IDataProtector _protector;
    private readonly string _layoutsDirectory;
    private readonly object _sync = new();

    public ErdLayoutStore(IHostEnvironment environment, IDataProtectionProvider dataProtectionProvider, IConfiguration configuration)
    {
        var localApplicationDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationDataDirectory))
        {
            localApplicationDataDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "UserData");
        }

        var configuredDirectory = configuration["ErdLayouts:Directory"];
        _layoutsDirectory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(localApplicationDataDirectory, "DatabaseProfiler", "ErdLayouts")
            : configuredDirectory;

        Directory.CreateDirectory(_layoutsDirectory);
        _protector = dataProtectionProvider.CreateProtector(ProtectionPurpose);
    }

    public ErdLayoutState? Load(string userScopeId, string provider, string database, string schemaScopeKey)
    {
        lock (_sync)
        {
            var filePath = ResolveFilePath(userScopeId, provider, database, schemaScopeKey);
            if (!File.Exists(filePath))
            {
                return null;
            }

            try
            {
                var protectedPayload = File.ReadAllText(filePath);
                var payload = _protector.Unprotect(protectedPayload);
                var state = JsonSerializer.Deserialize<ErdLayoutState>(payload, JsonOptions);
                if (state is null)
                {
                    return null;
                }

                Normalize(state);
                return state;
            }
            catch
            {
                return null;
            }
        }
    }

    public void Save(string userScopeId, string provider, string database, string schemaScopeKey, ErdLayoutState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_sync)
        {
            Normalize(state);
            state.SchemaScopeKey = NormalizeScopeKey(schemaScopeKey);
            state.SavedAtUtc = DateTimeOffset.UtcNow;

            var json = JsonSerializer.Serialize(state, JsonOptions);
            var protectedPayload = _protector.Protect(json);
            var filePath = ResolveFilePath(userScopeId, provider, database, schemaScopeKey);
            var tempPath = filePath + ".tmp";

            File.WriteAllText(tempPath, protectedPayload);
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            File.Move(tempPath, filePath);
        }
    }

    public bool Delete(string userScopeId, string provider, string database, string schemaScopeKey)
    {
        lock (_sync)
        {
            var filePath = ResolveFilePath(userScopeId, provider, database, schemaScopeKey);
            if (!File.Exists(filePath))
            {
                return false;
            }

            File.Delete(filePath);
            return true;
        }
    }

    private string ResolveFilePath(string userScopeId, string provider, string database, string schemaScopeKey)
    {
        var scope = string.IsNullOrWhiteSpace(userScopeId) ? "anon:default" : userScopeId.Trim();
        var composite = $"{scope}|{provider.Trim()}|{database.Trim()}|{NormalizeScopeKey(schemaScopeKey)}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(composite))).ToLowerInvariant();
        return Path.Combine(_layoutsDirectory, $"{hash}.json");
    }

    private static string NormalizeScopeKey(string? schemaScopeKey)
    {
        return string.IsNullOrWhiteSpace(schemaScopeKey)
            ? "all"
            : schemaScopeKey.Trim().ToLowerInvariant();
    }

    private static void Normalize(ErdLayoutState state)
    {
        state.SchemaScopeKey = NormalizeScopeKey(state.SchemaScopeKey);
        state.LayoutMode = NormalizeEnumValue(state.LayoutMode, ["auto", "top-down", "left-to-right", "manual"], "auto");
        state.SpacingMode = NormalizeEnumValue(state.SpacingMode, ["compact", "normal", "spacious"], "normal");
        state.FontMode = NormalizeEnumValue(state.FontMode, ["small", "medium", "large"], "medium");
        state.ZoomScale = Math.Clamp(state.ZoomScale, 0.5, 2.5);

        state.Nodes = state.Nodes
            .Where(item => !string.IsNullOrWhiteSpace(item.NodeKey))
            .Select(item => new ErdNodeLayoutState
            {
                NodeKey = item.NodeKey.Trim(),
                X = item.X,
                Y = item.Y,
                IsLocked = item.IsLocked
            })
            .ToList();

        state.Annotations = state.Annotations
            .Where(item => !string.IsNullOrWhiteSpace(item.AnnotationKey) && !string.IsNullOrWhiteSpace(item.Text))
            .Select(item => item with
            {
                AnnotationKey = item.AnnotationKey.Trim(),
                Text = item.Text.Trim(),
                AnchorType = string.IsNullOrWhiteSpace(item.AnchorType) ? "canvas" : item.AnchorType.Trim(),
                StyleKey = string.IsNullOrWhiteSpace(item.StyleKey) ? null : item.StyleKey.Trim(),
                AnchorKey = string.IsNullOrWhiteSpace(item.AnchorKey) ? null : item.AnchorKey.Trim()
            })
            .ToList();
    }

    private static string NormalizeEnumValue(string? candidate, IReadOnlyList<string> allowed, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(candidate)
            && allowed.Contains(candidate.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return candidate.Trim().ToLowerInvariant();
        }

        return fallback;
    }
}
