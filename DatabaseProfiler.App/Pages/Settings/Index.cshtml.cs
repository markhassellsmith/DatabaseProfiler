using DatabaseProfiler.App.Services.Connections;
using DatabaseProfiler.App.Services.Settings;
using DatabaseProfiler.App.Services.Theme;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Settings;

public class IndexModel : PageModel
{
    private const string AnonymousSettingsScopeCookie = "DatabaseProfiler.AnonymousSettingsScope";
    private readonly IUserSettingsStore _settingsStore;

    public IndexModel(IUserSettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
    }

    [BindProperty]
    public UserSettingsModel Settings { get; set; } = new();

    public string? StatusMessage { get; private set; }

    public void OnGet()
    {
        var scopeId = GetOrCreateUserScopeId();
        Settings = _settingsStore.Load(scopeId);
        Settings.Theme = HttpContext.GetTheme().ToString();
        ApplyTableProfileSessionDefault(Settings.IncludeTableProfileInfoByDefault);
    }

    public IActionResult OnPostSave()
    {
        var scopeId = GetOrCreateUserScopeId();
        _settingsStore.Save(scopeId, Settings);

        if (ThemeSessionState.TryParseTheme(Settings.Theme, out var theme))
        {
            HttpContext.SetTheme(theme);
        }

        ApplyTableProfileSessionDefault(Settings.IncludeTableProfileInfoByDefault);
        StatusMessage = "Settings saved.";
        return RedirectToPage(new { saved = true });
    }

    public IActionResult OnPostRestoreDefaults()
    {
        var scopeId = GetOrCreateUserScopeId();
        var defaults = new UserSettingsModel();
        _settingsStore.Save(scopeId, defaults);
        HttpContext.SetTheme(AppTheme.Light);
        ApplyTableProfileSessionDefault(defaults.IncludeTableProfileInfoByDefault);
        return RedirectToPage(new { saved = true });
    }

    private void ApplyTableProfileSessionDefault(bool includeTableProfileInfo)
    {
        var connection = HttpContext.Session.GetConnection();
        if (connection is null)
        {
            return;
        }

        connection.IncludeTableProfileInfo = includeTableProfileInfo;
        HttpContext.Session.SetConnection(connection);
    }

    private string GetOrCreateUserScopeId()
    {
        if (User.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(User.Identity.Name))
        {
            return $"auth:{User.Identity.Name}";
        }

        if (Request.Cookies.TryGetValue(AnonymousSettingsScopeCookie, out var existingScopeId)
            && Guid.TryParse(existingScopeId, out _))
        {
            return $"anon:{existingScopeId}";
        }

        var generatedScopeId = Guid.NewGuid().ToString("N");
        Response.Cookies.Append(AnonymousSettingsScopeCookie, generatedScopeId, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddYears(2)
        });

        return $"anon:{generatedScopeId}";
    }
}
