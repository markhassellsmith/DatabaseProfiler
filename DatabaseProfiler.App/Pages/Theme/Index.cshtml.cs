using DatabaseProfiler.App.Services.Theme;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Theme;

public class IndexModel : PageModel
{
    [BindProperty]
    public string? Theme { get; set; }

    [BindProperty]
    public string? ReturnUrl { get; set; }

    public IActionResult OnPost()
    {
        if (ThemeSessionState.TryParseTheme(Theme, out var theme))
        {
            HttpContext.SetTheme(theme);
        }

        if (!string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl))
        {
            return Redirect(ReturnUrl);
        }

        return RedirectToPage("/Index");
    }
}
