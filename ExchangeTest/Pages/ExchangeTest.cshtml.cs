using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Exchange.WebServices.Data;

namespace ExchangeTest.Pages
{
    public class ExchangeTestModel : PageModel
    {
        [BindProperty]
        public string Username { get; set; } = "";

        [BindProperty]
        public string Email { get; set; } = "";

        [BindProperty]
        public string Password { get; set; } = "";

        public string? TestResult { get; set; }
        public bool TestSuccess { get; set; }
        public string? ErrorDetails { get; set; }

        public void OnGet()
        {
        }

        public IActionResult OnPost()
        {
            if (string.IsNullOrEmpty(Username) || string.IsNullOrEmpty(Password))
            {
                TestResult = "Please enter username and password";
                return Page();
            }

            var service = new ExchangeService(ExchangeVersion.Exchange2013_SP1);
            var urls = new[] {
                "https://exchange.fdnet.se/EWS/Exchange.asmx",
                "https://exchange.fdnet.se/ews/exchange.asmx"
            };
            var credentials = new[] {
                Username,
                $"FDNET\\{Username}",
                $"{Username}@fdnet.se"
            };

            string errorMessage = "";

            for (int i = 0; i < urls.Length; i++)
            {
                service.Url = new Uri(urls[i]);

                for (int j = 0; j < credentials.Length; j++)
                {
                    try
                    {
                        service.Credentials = new WebCredentials(credentials[j], Password);
                        var inbox = Folder.Bind(service, WellKnownFolderName.Inbox);

                        TestSuccess = true;
                        TestResult = $"SUCCESS! URL: {urls[i]}, Credentials: {credentials[j]}, Inbox count: {inbox.TotalCount}";
                        return Page();
                    }
                    catch (Exception ex)
                    {
                        errorMessage = ex.Message;
                    }
                }
            }

            TestSuccess = false;
            TestResult = "All attempts failed";
            ErrorDetails = errorMessage;
            return Page();
        }
    }
}