using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ExchangeTest.Models;
using ExchangeTest.Services;
using ExchangeTest.Extensions;
using ExchangeTest.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Exchange.WebServices.Data;

namespace ExchangeTest.Pages
{
    public class MyMeetingsModel : PageModel
    {
        private readonly MeetingService _meetingService;
        private readonly ProfileService _profileService;
        private readonly AppDbContext _context;
        private readonly ILogger<MyMeetingsModel> _logger;

        public MyMeetingsModel(MeetingService meetingService, ProfileService profileService, AppDbContext context, ILogger<MyMeetingsModel> logger)
        {
            _meetingService = meetingService;
            _profileService = profileService;
            _context = context;
            _logger = logger;
        }

        // Past meetings where current user is subordinate (meetings with their manager)
        public List<CompletedMeeting> PastMeetingsAsSubordinate { get; set; } = new();

        // Past meetings where current user is manager (meetings with their team)
        public List<CompletedMeeting> PastMeetingsAsManager { get; set; } = new();

        // Future scheduled meetings (both as manager and subordinate)
        public List<object> FutureMeetings { get; set; } = new(); // Mix of Meeting objects with role info

        public string? CurrentUsername { get; set; }
        public Profile? CurrentProfile { get; set; }
        public string? SyncResult { get; set; }
        public bool SyncSuccess { get; set; }
        public DateTime LastSyncTime { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/MyMeetings" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    return RedirectToPage("/Login", new { returnUrl = "/MyMeetings" });
                }

                await LoadMeetingsAsync();
                await PrepareViewDataAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading meetings for user {Username}", CurrentUsername);
                SyncResult = $"❌ Fel vid inläsning av möten: {ex.Message}";
                SyncSuccess = false;
            }

            return Page();
        }

        public async Task<IActionResult> OnPostSyncAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/MyMeetings" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    return RedirectToPage("/Login", new { returnUrl = "/MyMeetings" });
                }

                var service = EnterpriseSecureExchangeHelper.GetAuthenticatedService(HttpContext.Session);
                var syncedMeetings = await _meetingService.SyncWithExchangeAsync(service);

                SyncSuccess = true;
                SyncResult = $"✅ Synkroniserade {syncedMeetings.Count} möten med Exchange";
                LastSyncTime = DateTime.Now;

                var outOfSync = syncedMeetings.Count(m => m.IsOutOfSync);
                if (outOfSync > 0)
                {
                    SyncResult += $"\n⚠️ {outOfSync} möten har ändringar i Outlook";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error syncing meetings for user {Username}", CurrentUsername);
                SyncSuccess = false;
                SyncResult = $"❌ Synkronisering misslyckades: {ex.Message}";
            }

            await LoadMeetingsAsync();
            await PrepareViewDataAsync();
            return Page();
        }

        private async System.Threading.Tasks.Task LoadMeetingsAsync()
        {
            if (CurrentProfile == null) return;

            // 1. Past meetings where current user is subordinate
            PastMeetingsAsSubordinate = await _context.CompletedMeetings
                .Where(m => m.SubordinateId == CurrentProfile.Id)
                .OrderByDescending(m => m.MeetingDate)
                .ToListAsync();

            // 2. Past meetings where current user is manager
            PastMeetingsAsManager = await _context.CompletedMeetings
                .Where(m => m.ManagerId == CurrentProfile.Id)
                .OrderByDescending(m => m.MeetingDate)
                .ToListAsync();

            // 3. Future scheduled meetings (both roles)
            var futureAsManager = await _context.Meetings
                .Where(m => m.ManagerId == CurrentProfile.Id && m.Start >= DateTime.Today)
                .OrderBy(m => m.Start)
                .ToListAsync();

            var futureAsSubordinate = await _context.Meetings
                .Where(m => m.SubordinateId == CurrentProfile.Id && m.Start >= DateTime.Today)
                .OrderBy(m => m.Start)
                .ToListAsync();

            // Combine future meetings with role information and Exchange status
            FutureMeetings = new List<object>();

            // Get Exchange service for checking attendee status
            ExchangeService? exchangeService = null;
            try
            {
                exchangeService = EnterpriseSecureExchangeHelper.GetAuthenticatedService(HttpContext.Session);
                _logger.LogInformation("Exchange service obtained successfully");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not get Exchange service, attendee status will show as Unknown");
            }

            foreach (var meeting in futureAsManager)
            {
                var attendeeStatus = await GetAttendeeResponseStatus(exchangeService, meeting, meeting.SubordinateId);
                _logger.LogInformation("Meeting {MeetingId} as Manager - Attendee status: {Status}", meeting.Id, attendeeStatus);

                FutureMeetings.Add(new
                {
                    Meeting = meeting,
                    Role = "Manager",
                    OtherPersonId = meeting.SubordinateId,
                    OtherPersonName = await GetPersonNameAsync(meeting.SubordinateId),
                    AttendeeStatus = attendeeStatus
                });
            }

            foreach (var meeting in futureAsSubordinate)
            {
                var attendeeStatus = await GetAttendeeResponseStatus(exchangeService, meeting, meeting.ManagerId);
                _logger.LogInformation("Meeting {MeetingId} as Subordinate - Attendee status: {Status}", meeting.Id, attendeeStatus);

                FutureMeetings.Add(new
                {
                    Meeting = meeting,
                    Role = "Subordinate",
                    OtherPersonId = meeting.ManagerId,
                    OtherPersonName = await GetPersonNameAsync(meeting.ManagerId),
                    AttendeeStatus = attendeeStatus
                });
            }

            // Sort all future meetings by date
            FutureMeetings = FutureMeetings
                .OrderBy(m => ((Meeting)((dynamic)m).Meeting).Start)
                .ToList();
        }

        private async Task<string> GetAttendeeResponseStatus(ExchangeService? exchangeService, Meeting meeting, int attendeePersonId)
        {
            // If no Exchange service, return simple fallback status
            if (exchangeService == null)
            {
                _logger.LogWarning("Exchange service is null for meeting {MeetingId}", meeting.Id);
                return "NoResponse"; // Fallback to a reasonable default
            }

            // If no Exchange ID, this meeting wasn't created through Exchange
            if (string.IsNullOrEmpty(meeting.ExchangeId))
            {
                _logger.LogWarning("Meeting {MeetingId} has no ExchangeId", meeting.Id);
                return "NoResponse"; // Local meeting, no Exchange status
            }

            try
            {
                // Get the attendee's email
                var attendeeEmail = await GetPersonEmailAsync(attendeePersonId);
                if (string.IsNullOrEmpty(attendeeEmail))
                {
                    _logger.LogWarning("Could not find email for person {PersonId}", attendeePersonId);
                    return "Unknown";
                }

                _logger.LogInformation("Checking attendee status for {Email} in meeting {ExchangeId}", attendeeEmail, meeting.ExchangeId);

                // Bind to the Exchange appointment
                var appointment = Appointment.Bind(exchangeService, new ItemId(meeting.ExchangeId),
                    new PropertySet(AppointmentSchema.RequiredAttendees, AppointmentSchema.OptionalAttendees, AppointmentSchema.Subject));

                _logger.LogInformation("Successfully bound to Exchange appointment: {Subject}", appointment.Subject);

                // Check all attendees for the specific person
                var allAttendees = new List<Attendee>();
                if (appointment.RequiredAttendees != null)
                {
                    allAttendees.AddRange(appointment.RequiredAttendees);
                    _logger.LogInformation("Found {Count} required attendees", appointment.RequiredAttendees.Count);
                }
                if (appointment.OptionalAttendees != null)
                {
                    allAttendees.AddRange(appointment.OptionalAttendees);
                    _logger.LogInformation("Found {Count} optional attendees", appointment.OptionalAttendees.Count);
                }

                _logger.LogInformation("Total attendees: {Count}", allAttendees.Count);
                foreach (var att in allAttendees)
                {
                    _logger.LogInformation("Attendee: {Address} - Response: {Response}", att.Address, att.ResponseType);
                }

                var targetAttendee = allAttendees.FirstOrDefault(a =>
                    a.Address?.ToLower() == attendeeEmail.ToLower());

                if (targetAttendee != null)
                {
                    _logger.LogInformation("Found target attendee {Email} with response {Response}", attendeeEmail, targetAttendee.ResponseType);

                    return targetAttendee.ResponseType switch
                    {
                        MeetingResponseType.Accept => "Accepted",
                        MeetingResponseType.Tentative => "Tentative",
                        MeetingResponseType.Decline => "Declined",
                        MeetingResponseType.NoResponseReceived => "NoResponse",
                        MeetingResponseType.Organizer => "Organizer",
                        MeetingResponseType.Unknown => "NoResponse", // Handle Unknown as NoResponse
                        _ => "NoResponse" // Default to NoResponse instead of Unknown
                    };
                }
                else
                {
                    _logger.LogWarning("Target attendee {Email} not found in attendee list", attendeeEmail);
                    return "NoResponse"; // Probably invited but not in attendee list yet
                }
            }
            catch (ServiceResponseException ex)
            {
                _logger.LogError(ex, "Exchange service error getting attendee status for meeting {ExchangeId}: {Error}", meeting.ExchangeId, ex.Message);
                return "Unknown";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting attendee status for meeting {MeetingId}: {Error}", meeting.Id, ex.Message);
                return "Unknown";
            }
        }

        private async Task<string> GetPersonEmailAsync(int personId)
        {
            try
            {
                var profile = await _profileService.GetProfileByIdAsync(personId);
                return profile?.Email ?? "";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting email for person {PersonId}", personId);
                return "";
            }
        }

        private async Task<string> GetPersonNameAsync(int personId)
        {
            try
            {
                var profile = await _profileService.GetProfileByIdAsync(personId);
                return profile?.DisplayName ?? $"Okänd användare {personId}";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting name for person {PersonId}", personId);
                return $"Okänd användare {personId}";
            }
        }

        private async System.Threading.Tasks.Task PrepareViewDataAsync()
        {
            // Prepare data for modal details
            var allMeetingDetails = new List<object>();

            // Add past meetings as subordinate
            foreach (var meeting in PastMeetingsAsSubordinate)
            {
                var managerName = await GetPersonNameAsync(meeting.ManagerId);
                allMeetingDetails.Add(new
                {
                    id = $"completed_sub_{meeting.Id}",
                    subject = meeting.Subject,
                    meetingDate = meeting.MeetingDate,
                    notes = meeting.Notes ?? "Inga anteckningar tillgängliga",
                    role = "Subordinate",
                    otherPerson = managerName,
                    attendeeStatus = "Completed" // Past meetings are always completed
                });
            }

            // Add past meetings as manager
            foreach (var meeting in PastMeetingsAsManager)
            {
                var subordinateName = await GetPersonNameAsync(meeting.SubordinateId);
                allMeetingDetails.Add(new
                {
                    id = $"completed_mgr_{meeting.Id}",
                    subject = meeting.Subject,
                    meetingDate = meeting.MeetingDate,
                    notes = meeting.Notes ?? "Inga anteckningar tillgängliga",
                    role = "Manager",
                    otherPerson = subordinateName,
                    attendeeStatus = "Completed" // Past meetings are always completed
                });
            }

            // Add future meetings
            foreach (var futureItem in FutureMeetings)
            {
                dynamic item = futureItem;
                Meeting meeting = item.Meeting;
                allMeetingDetails.Add(new
                {
                    id = $"scheduled_{item.Role.ToLower()}_{meeting.Id}",
                    subject = meeting.Subject,
                    meetingDate = meeting.Start,
                    notes = meeting.Body ?? "Ingen beskrivning tillgänglig",
                    role = item.Role,
                    otherPerson = item.OtherPersonName,
                    attendeeStatus = item.AttendeeStatus
                });
            }

            ViewData["MeetingDetailsJson"] = System.Text.Json.JsonSerializer.Serialize(allMeetingDetails);
        }

        // Helper methods for time formatting in Swedish
        public string GetTimeAgo(DateTime dateTime)
        {
            var timeSpan = DateTime.Now - dateTime;

            if (timeSpan.TotalDays >= 365)
            {
                int years = (int)(timeSpan.TotalDays / 365);
                return $"{years} år sedan";
            }
            else if (timeSpan.TotalDays >= 30)
            {
                int months = (int)(timeSpan.TotalDays / 30);
                return $"{months} månad{(months > 1 ? "er" : "")} sedan";
            }
            else if (timeSpan.TotalDays >= 7)
            {
                int weeks = (int)(timeSpan.TotalDays / 7);
                return $"{weeks} veck{(weeks > 1 ? "or" : "a")} sedan";
            }
            else if (timeSpan.TotalDays >= 1)
            {
                int days = (int)timeSpan.TotalDays;
                return $"{days} dag{(days > 1 ? "ar" : "")} sedan";
            }
            else if (timeSpan.TotalHours >= 1)
            {
                int hours = (int)timeSpan.TotalHours;
                return $"{hours} timm{(hours > 1 ? "ar" : "e")} sedan";
            }
            else if (timeSpan.TotalMinutes >= 1)
            {
                int minutes = (int)timeSpan.TotalMinutes;
                return $"{minutes} minut{(minutes > 1 ? "er" : "")} sedan";
            }
            else
            {
                return "Nyss";
            }
        }

        public string GetTimeUntil(DateTime dateTime)
        {
            var timeSpan = dateTime - DateTime.Now;

            if (timeSpan.TotalDays >= 365)
            {
                int years = (int)(timeSpan.TotalDays / 365);
                return $"om {years} år";
            }
            else if (timeSpan.TotalDays >= 30)
            {
                int months = (int)(timeSpan.TotalDays / 30);
                return $"om {months} månad{(months > 1 ? "er" : "")}";
            }
            else if (timeSpan.TotalDays >= 7)
            {
                int weeks = (int)(timeSpan.TotalDays / 7);
                return $"om {weeks} veck{(weeks > 1 ? "or" : "a")}";
            }
            else if (timeSpan.TotalDays >= 1)
            {
                int days = (int)timeSpan.TotalDays;
                return $"om {days} dag{(days > 1 ? "ar" : "")}";
            }
            else if (timeSpan.TotalHours >= 1)
            {
                int hours = (int)timeSpan.TotalHours;
                return $"om {hours} timm{(hours > 1 ? "ar" : "e")}";
            }
            else if (timeSpan.TotalMinutes >= 1)
            {
                int minutes = (int)timeSpan.TotalMinutes;
                return $"om {minutes} minut{(minutes > 1 ? "er" : "")}";
            }
            else
            {
                return "Börjar snart";
            }
        }

        public bool IsUpcoming(DateTime dateTime)
        {
            var timeUntil = dateTime - DateTime.Now;
            return timeUntil.TotalHours <= 24 && timeUntil.TotalHours > 0; // Next 24 hours
        }
    }
}