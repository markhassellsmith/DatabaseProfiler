using DatabaseProfiler.App.Pages.Settings;
using DatabaseProfiler.App.Services.Settings;
using DatabaseProfiler.App.Services.Theme;
using DatabaseProfiler.Tests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SettingsThemeTests
{
    [TestMethod]
    [DataRow("Dark", "Light", "Dark")]
    [DataRow("LightAdobe", "Dark", "LightAdobe")]
    [DataRow("Ocean", "Dark", "Light")]
    public void OnGet_ShowsActiveThemeInsteadOfStoredPreference(string cookieTheme, string storedTheme, string expectedTheme)
    {
        var context = new DefaultHttpContext { Session = new InMemorySession() };
        context.Request.Headers.Cookie = $"DatabaseProfiler.AppTheme={cookieTheme}";
        var store = new TestSettingsStore { StoredTheme = storedTheme };
        var page = new IndexModel(store) { PageContext = new PageContext { HttpContext = context } };

        page.OnGet();

        Assert.AreEqual(expectedTheme, page.Settings.Theme);
        Assert.AreEqual(context.GetTheme().ToString(), page.Settings.Theme);
        Assert.AreEqual(storedTheme, store.StoredTheme);
    }

    private sealed class TestSettingsStore : IUserSettingsStore
    {
        public string StoredTheme { get; set; } = "Light";

        public UserSettingsModel Load(string userScopeId) => new() { Theme = StoredTheme };

        public void Save(string userScopeId, UserSettingsModel settings) => StoredTheme = settings.Theme;
    }
}
