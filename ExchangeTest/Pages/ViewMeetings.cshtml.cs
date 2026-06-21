using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ExchangeTest.Services;
using ExchangeTest.Data; // For CompletedMeeting and ScheduledMeeting
using ExchangeTest.Models;
using ExchangeTest.Extensions;

namespace ExchangeTest.Pages
{
    public class ViewMeetingsModel : PageModel
    {
        private readonly MeetingService _meetingService;
        private readonly ProfileService _profileService;
        private readonly SubordinateService _subordinateService;

        public ViewMeetingsModel(MeetingService meetingService, ProfileService profileService, SubordinateService subordinateService)
        {
            _meetingService = meetingService;
            _profileService = profileService;
            _subordinateService = subordinateService;
        }

        [BindProperty(SupportsGet = true)]
        public int SubordinateId { get; set; }

        public string SubordinateName { get; set; } = "";
        public List<CompletedMeeting> PastMeetings { get; set; } = new();
        public List<Meeting> Meetings { get; set; } = new();

        public async Task<IActionResult> OnGetAsync()
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = $"/ViewMeetings?SubordinateId={SubordinateId}" });
            }

            if (SubordinateId == 0)
            {
                return RedirectToPage("/Subordinates");
            }

            var currentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
            if (currentProfile == null)
            {
                return RedirectToPage("/Login");
            }

            if (!await _subordinateService.IsTransitiveSubordinateOfAsync(currentProfile.Id, SubordinateId))
            {
                return RedirectToPage("/Subordinates");
            }

            try
            {
                // Get all meetings for this subordinate
                var (completed, scheduled) = await _meetingService.GetMeetingsForSubordinateAsync(SubordinateId);

                // Get subordinate name from your existing data
                SubordinateName = await GetSubordinateNameAsync(SubordinateId);

                // Assign the results
                PastMeetings = completed; // All completed meetings are "past"
                Meetings = scheduled; // All non-completed scheduled meetings are "planned"

                ViewData["MeetingDetailsJson"] = System.Text.Json.JsonSerializer.Serialize(
                    completed.Select(m => new {
                        id = $"completed_{m.Id}",
                        subject = m.Subject,
                        meetingDate = m.MeetingDate,
                        notes = m.Notes ?? "No notes available"
                    }).Union(
                    scheduled.Select(m => new {
                        id = $"scheduled_{m.Id}",
                        subject = m.Subject,
                        meetingDate = m.Start, // Using Start as the meeting date
                        notes = m.Body ?? "No description available" // Assuming Body is the notes equivalent
                    }))
                );


                return Page();
            }
            catch (Exception ex)
            {
                // Log error and redirect with error message
                TempData["Error"] = "Failed to load meetings for this subordinate.";
                return RedirectToPage("/Subordinates");
            }
        }

        private async Task<string> GetSubordinateNameAsync(int subordinateId)
        {
            try
            {
                var profile = await _profileService.GetProfileByIdAsync(subordinateId);
                return profile?.DisplayName ?? $"Unknown User {subordinateId}";
            }
            catch
            {
                return $"Unknown User {subordinateId}";
            }
        }

        // Helper methods for completed meetings (uses MeetingDate)
        public string GetTimeAgo(DateTime dateTime)
        {
            var timeSpan = DateTime.Now - dateTime;

            if (timeSpan.TotalDays >= 365)
            {
                int years = (int)(timeSpan.TotalDays / 365);
                return $"{years} year{(years > 1 ? "s" : "")} ago";
            }
            else if (timeSpan.TotalDays >= 30)
            {
                int months = (int)(timeSpan.TotalDays / 30);
                return $"{months} month{(months > 1 ? "s" : "")} ago";
            }
            else if (timeSpan.TotalDays >= 7)
            {
                int weeks = (int)(timeSpan.TotalDays / 7);
                return $"{weeks} week{(weeks > 1 ? "s" : "")} ago";
            }
            else if (timeSpan.TotalDays >= 1)
            {
                int days = (int)timeSpan.TotalDays;
                return $"{days} day{(days > 1 ? "s" : "")} ago";
            }
            else if (timeSpan.TotalHours >= 1)
            {
                int hours = (int)timeSpan.TotalHours;
                return $"{hours} hour{(hours > 1 ? "s" : "")} ago";
            }
            else if (timeSpan.TotalMinutes >= 1)
            {
                int minutes = (int)timeSpan.TotalMinutes;
                return $"{minutes} minute{(minutes > 1 ? "s" : "")} ago";
            }
            else
            {
                return "Just now";
            }
        }

        // Helper methods for scheduled meetings (uses ScheduledDate)
        public string GetTimeUntil(DateTime dateTime)
        {
            var timeSpan = dateTime - DateTime.Now;

            if (timeSpan.TotalDays >= 365)
            {
                int years = (int)(timeSpan.TotalDays / 365);
                return $"in {years} year{(years > 1 ? "s" : "")}";
            }
            else if (timeSpan.TotalDays >= 30)
            {
                int months = (int)(timeSpan.TotalDays / 30);
                return $"in {months} month{(months > 1 ? "s" : "")}";
            }
            else if (timeSpan.TotalDays >= 7)
            {
                int weeks = (int)(timeSpan.TotalDays / 7);
                return $"in {weeks} week{(weeks > 1 ? "s" : "")}";
            }
            else if (timeSpan.TotalDays >= 1)
            {
                int days = (int)timeSpan.TotalDays;
                return $"in {days} day{(days > 1 ? "s" : "")}";
            }
            else if (timeSpan.TotalHours >= 1)
            {
                int hours = (int)timeSpan.TotalHours;
                return $"in {hours} hour{(hours > 1 ? "s" : "")}";
            }
            else if (timeSpan.TotalMinutes >= 1)
            {
                int minutes = (int)timeSpan.TotalMinutes;
                return $"in {minutes} minute{(minutes > 1 ? "s" : "")}";
            }
            else
            {
                return "Starting soon";
            }
        }

        public bool IsUpcoming(DateTime dateTime)
        {
            var timeUntil = dateTime - DateTime.Now;
            return timeUntil.TotalHours <= 24 && timeUntil.TotalHours > 0; // Next 24 hours
        }
    }
}