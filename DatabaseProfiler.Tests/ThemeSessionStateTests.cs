using DatabaseProfiler.App.Services.Theme;
using DatabaseProfiler.Tests.TestDoubles;
using Microsoft.AspNetCore.Http;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class ThemeSessionStateTests
{
    [TestMethod]
    [DataRow(AppTheme.LightColors)]
    [DataRow(AppTheme.LightAdobe)]
    public void Theme_RoundTripsThroughSessionAndCookie(AppTheme theme)
    {
        var session = new InMemorySession();
        var context = new DefaultHttpContext { Session = session };

        context.SetTheme(theme);

        Assert.AreEqual(theme, session.GetTheme());
        StringAssert.Contains(context.Response.Headers.SetCookie.ToString(), $"DatabaseProfiler.AppTheme={theme}");

        var nextRequest = new DefaultHttpContext { Session = new InMemorySession() };
        nextRequest.Request.Headers.Cookie = $"DatabaseProfiler.AppTheme={theme}";
        Assert.AreEqual(theme, nextRequest.GetTheme());
    }

    [TestMethod]
    [DataRow("Ocean")]
    [DataRow("2")]
    public void RetiredTheme_FallsBackToLight(string retiredTheme)
    {
        var session = new InMemorySession();
        session.SetString("DatabaseProfiler.AppTheme", retiredTheme);
        var context = new DefaultHttpContext { Session = session };
        context.Request.Headers.Cookie = $"DatabaseProfiler.AppTheme={retiredTheme}";

        Assert.AreEqual(AppTheme.Light, session.GetTheme());
        Assert.AreEqual(AppTheme.Light, context.GetTheme());
        Assert.IsFalse(ThemeSessionState.TryParseTheme(retiredTheme, out _));
    }
}
