using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DatabaseProfiler.App.Pages.Legal
{
    public class CopyrightModel : PageModel
    {
        public string ApplicationName { get; set; } = "Database Profiler";
        public string ApplicationVersion { get; set; } = "1.0.0";
        public string CopyrightYear { get; set; } = DateTime.Now.Year.ToString();
        public string OrganizationName { get; set; } = "Your Organization";
        public string LicenseType { get; set; } = "MIT License";
        public string LicenseUrl { get; set; } = "https://opensource.org/licenses/MIT";

        public void OnGet()
        {
            // Page initialization if needed
        }
    }
}
