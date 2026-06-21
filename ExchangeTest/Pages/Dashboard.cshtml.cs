using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ExchangeTest.Models;
using ExchangeTest.Services;
using ExchangeTest.Extensions;

namespace ExchangeTest.Pages
{
    public class DashboardModel : PageModel
    {
        private readonly ProfileService _profileService;

        public DashboardModel(ProfileService profileService)
        {
            _profileService = profileService;
        }

        public string? CurrentUsername { get; set; }
        public Profile? CurrentProfile { get; set; }
        public int? InboxCount { get; set; }
        public string? ErrorMessage { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/Dashboard" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            // Load current user profile
            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Could not load user profile: {ex.Message}";
            }

            // Try to get some basic info to verify connection
            try
            {
                var service = EnterpriseSecureExchangeHelper.GetAuthenticatedService(HttpContext.Session);
                var inbox = Microsoft.Exchange.WebServices.Data.Folder.Bind(
                    service,
                    Microsoft.Exchange.WebServices.Data.WellKnownFolderName.Inbox);
                InboxCount = inbox.TotalCount;
            }
            catch (Exception ex)
            {
                if (ErrorMessage == null) // Don't overwrite profile error
                {
                    ErrorMessage = $"Could not connect to Exchange: {ex.Message}";
                }
            }

            return Page();
        }

        public IActionResult OnPostLogout()
        {
            EnterpriseSecureExchangeHelper.ClearCredentials(HttpContext.Session);
            return RedirectToPage("/Login");
        }
    }
}