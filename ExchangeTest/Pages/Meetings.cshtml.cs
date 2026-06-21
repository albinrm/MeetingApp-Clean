using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ExchangeTest.Models;
using ExchangeTest.Services;

namespace ExchangeTest.Pages
{
    public class MeetingsModel : PageModel
    {
        private readonly MeetingService _meetingService;

        public MeetingsModel(MeetingService meetingService)
        {
            _meetingService = meetingService;
        }

        public List<Meeting> AllMeetings { get; set; } = new();
        public List<Meeting> UpcomingMeetings { get; set; } = new();
        public List<Meeting> OutOfSyncMeetings { get; set; } = new();
        public string? CurrentUsername { get; set; }
        public string? SyncResult { get; set; }
        public bool SyncSuccess { get; set; }
        public DateTime LastSyncTime { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/Meetings" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);
            await LoadMeetingsAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostSyncAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/Meetings" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            try
            {
                var service = EnterpriseSecureExchangeHelper.GetAuthenticatedService(HttpContext.Session);
                var syncedMeetings = await _meetingService.SyncWithExchangeAsync(service);

                SyncSuccess = true;
                SyncResult = $"✅ Synced {syncedMeetings.Count} meetings with Exchange";
                LastSyncTime = DateTime.Now;

                var outOfSync = syncedMeetings.Count(m => m.IsOutOfSync);
                if (outOfSync > 0)
                {
                    SyncResult += $"\n⚠️ {outOfSync} meetings have changes in Outlook";
                }
            }
            catch (Exception ex)
            {
                SyncSuccess = false;
                SyncResult = $"❌ Sync failed: {ex.Message}";
            }

            await LoadMeetingsAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostAcceptChangesAsync(int meetingId)
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login");
            }

            await _meetingService.AcceptExchangeChangesAsync(meetingId);

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteMeetingAsync(int meetingId)
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login");
            }

            await _meetingService.DeleteMeetingAsync(meetingId);

            return RedirectToPage();
        }

        private async Task LoadMeetingsAsync()
        {
            AllMeetings = await _meetingService.GetAllMeetingsAsync();
            UpcomingMeetings = await _meetingService.GetUpcomingMeetingsAsync();
            OutOfSyncMeetings = await _meetingService.GetOutOfSyncMeetingsAsync();
        }
    }
}