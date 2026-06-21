using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Exchange.WebServices.Data;
using ExchangeTest.Services;
using ExchangeTest.Extensions;

namespace ExchangeTest.Pages
{
    public class LoginModel : PageModel
    {
        private readonly ILogger<LoginModel> _logger;
        private readonly ProfileService _profileService;
        private readonly MeetingService _meetingService;

        public LoginModel(ILogger<LoginModel> logger, ProfileService profileService, MeetingService meetingService)
        {
            _logger = logger;
            _profileService = profileService;
            _meetingService = meetingService;
        }

        [BindProperty]
        public string Username { get; set; } = "";

        [BindProperty]
        public string Password { get; set; } = "";

        [BindProperty]
        public string? ReturnUrl { get; set; }

        public string? ErrorMessage { get; set; }
        public string? DebugInfo { get; set; }
        public string? ProfileInfo { get; set; }

        public void OnGet(string? returnUrl = null)
        {
            ReturnUrl = returnUrl ?? "/Dashboard";

            // If already logged in, redirect
            if (EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                Response.Redirect(ReturnUrl);
            }
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (string.IsNullOrEmpty(Username) || string.IsNullOrEmpty(Password))
            {
                ErrorMessage = "Please enter both username and password.";
                return Page();
            }

            try
            {
                DebugInfo = "Step 1: Starting login process...\n";

                // Test Exchange connection
                DebugInfo += "Step 2: Testing direct Exchange connection...\n";

                var testService = new ExchangeService(ExchangeVersion.Exchange2013_SP1);
                testService.Credentials = new WebCredentials(Username, Password);
                var cache = new System.Net.CredentialCache();
                cache.Add(new Uri("https://exchange.fdnet.se/"), "NTLM", new System.Net.NetworkCredential(Username, Password, "FDNETASP"));
                typeof(WebCredentials).GetField("credentials", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.SetValue(testService.Credentials, cache);
                testService.Url = new Uri("https://exchange.fdnet.se/EWS/Exchange.asmx");

                try
                {
                    var folder = Folder.Bind(testService, WellKnownFolderName.Calendar);
                    DebugInfo += "Step 3: ✅ Direct Exchange connection successful!\n";
                }
                catch (Exception directEx)
                {
                    ErrorMessage = $"❌ Direct Exchange connection failed: {directEx.Message}";
                    DebugInfo += $"Step 3: ❌ Direct Exchange failed: {directEx.Message}\n";
                    return Page();
                }

                // Test 2: Try our secure helper
                DebugInfo += "Step 4: Testing secure helper...\n";

                if (EnterpriseSecureExchangeHelper.StoreCredentials(HttpContext.Session, Username, Password, _logger))
                {
                    DebugInfo += "Step 5: ✅ Secure helper accepted credentials!\n";

                    // Test 3: Try to retrieve and use them
                    try
                    {
                        var service = EnterpriseSecureExchangeHelper.GetAuthenticatedService(HttpContext.Session, _logger);
                        DebugInfo += "Step 6: ✅ Retrieved service from helper!\n";

                        // Test the retrieved service
                        var testFolder = Folder.Bind(service, WellKnownFolderName.Calendar);
                        DebugInfo += "Step 7: ✅ Service works!\n";


                        DebugInfo += "Step 8: 🔄 Starting auto-sync...\n";

                        _ = System.Threading.Tasks.Task.Run(async () => // Add async here
                        {
                            // Use scoped service for auto-sync
                            using var scope = HttpContext.RequestServices.CreateScope();
                            var scopedMeetingService = scope.ServiceProvider.GetRequiredService<MeetingService>();

                            try
                            {
                                await AutoSyncCalendar(Username, service, scopedMeetingService);  // This now saves to database!
                                _logger.LogInformation("Auto-sync completed for user {Username}", Username);
                            }
                            catch (Exception syncEx)
                            {
                                _logger.LogError(syncEx, "Auto-sync failed for user {Username}", Username);
                            }
                        });

                        DebugInfo += "Step 9: ✅ Auto-sync started - redirecting to dashboard!\n";

                        // NEW: Step 4 - Handle user profile (email-based)
                        DebugInfo += "Step 10: Creating/updating user profile...\n";

                        try
                        {
                            // Let ProfileService handle all email detection and name extraction
                            var profile = await _profileService.CreateOrUpdateProfileAsync(Username, service);
                            DebugInfo += $"Step 9: ✅ Profile handled! User: {profile.FullNameOrEmail} ({profile.Email})\n";
                            ProfileInfo = $"Profile: {profile.FullNameOrEmail} ({profile.Email})";

                            // Store profile info in session
                            HttpContext.Session.SetCurrentProfileId(profile.Id);
                            HttpContext.Session.SetCurrentUserEmail(profile.Email);
                            HttpContext.Session.SetCurrentUserDisplayName(profile.DisplayName ?? profile.FullNameOrEmail);
                        }
                        catch (Exception profileEx)
                        {
                            _logger.LogError(profileEx, "Failed to create profile");
                            DebugInfo += $"Step 9: ❌ Profile creation failed: {profileEx.Message}\n";
                            // Don't continue if profile creation fails
                        }

                        DebugInfo += "Step 12: ✅ Login complete - redirecting to dashboard!\n";
                        return Redirect(ReturnUrl ?? "/Dashboard");
                    }
                    catch (Exception serviceEx)
                    {
                        ErrorMessage = $"❌ Service retrieval failed: {serviceEx.Message}";
                        DebugInfo += $"Step 6: ❌ Service retrieval failed: {serviceEx.Message}\n";
                    }
                }
                else
                {
                    ErrorMessage = "❌ Secure helper rejected credentials";
                    DebugInfo += "Step 5: ❌ Secure helper rejected credentials\n";
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"❌ Unexpected error: {ex.Message}";
                DebugInfo += $"❌ Unexpected error: {ex.Message}\n";
                _logger.LogError(ex, "Unexpected error during login for user: {Username}", Username);
            }

            return Page();
        }

        private async Task<string> TryGetEmailFromExchangeAsync(ExchangeService service)
        {
            try
            {
                // Method 1: Try ResolveName to get current user
                var resolutions = service.ResolveName("", ResolveNameSearchLocation.DirectoryOnly, false);
                if (resolutions.Count > 0)
                {
                    var email = resolutions[0].Contact?.EmailAddresses?[EmailAddressKey.EmailAddress1]?.Address;
                    if (!string.IsNullOrEmpty(email))
                    {
                        return email;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not get email using ResolveName");
            }

            try
            {
                // Method 2: Try to get some info from folder binding (less reliable)
                var inbox = Folder.Bind(service, WellKnownFolderName.Inbox);
                // This won't directly give us the email, but confirms connection works
                _logger.LogDebug("Successfully connected to inbox, but no direct email available");
                return ""; // Will fall back to construction
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not get email from Exchange folder info");
                return "";
            }
        }

        // 🔧 SIMPLER VERSION - accept all changes automatically
        private async System.Threading.Tasks.Task AutoSyncCalendar(string username, ExchangeService service, MeetingService meetingService)
            {
            try
            {

                // Sync with Exchange
                var syncedMeetings = await meetingService.SyncWithExchangeAsync(service);

                // Auto-accept ALL changes (no user intervention needed)
                foreach (var meeting in syncedMeetings)
                {
                    if (meeting.IsOutOfSync)
                    {
                        await meetingService.AcceptExchangeChangesAsync(meeting.Id);
                    }
                }

                _logger.LogInformation("Auto-sync completed for user {Username}. Processed {Count} meetings",
                    username, syncedMeetings.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auto-sync failed for user {Username}", username);
            }
        }
    }
}