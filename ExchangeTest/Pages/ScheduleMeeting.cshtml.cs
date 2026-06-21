using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Exchange.WebServices.Data;
using ExchangeTest.Models;
using ExchangeTest.Services;
using ExchangeTest.Extensions;

namespace ExchangeTest.Pages
{
    public class ScheduleMeetingModel : PageModel
    {
        private readonly MeetingService _meetingService;
        private readonly ProfileService _profileService;

        public ScheduleMeetingModel(MeetingService meetingService, ProfileService profileService)
        {
            _meetingService = meetingService;
            _profileService = profileService;
        }

        [BindProperty(SupportsGet = true)]
        public int SubordinateId { get; set; }

        [BindProperty]
        public int ManagerId { get; set; }

        [BindProperty]
        public string Subject { get; set; } = "";

        [BindProperty]
        public DateTime StartDate { get; set; } = DateTime.Today.AddDays(1);

        [BindProperty]
        public TimeSpan StartTime { get; set; } = new TimeSpan(9, 0, 0);

        [BindProperty]
        public int DurationMinutes { get; set; } = 20;

        [BindProperty]
        public string Location { get; set; } = "";

        [BindProperty]
        public string Body { get; set; } = "";

        [BindProperty]
        public string AttendeeEmail { get; set; } = "";

        [BindProperty]
        public string SubordinateEmail { get; set; } = "";

        public string? CurrentUsername { get; set; }
        public string? TestResult { get; set; }
        public bool TestSuccess { get; set; }
        public string? ErrorDetails { get; set; }

        public Profile? CurrentProfile { get; set; }
        public Profile? SubordinateProfile { get; set; }


        public async System.Threading.Tasks.Task<IActionResult> OnGetAsync()
        {

            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = $"/ScheduleMeeting?SubordinateId={SubordinateId}" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            try
            {
                // Load current user profile to get ManagerId
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile != null)
                {
                    ManagerId = CurrentProfile.Id;
                }

                // Load subordinate profile if SubordinateId is provided
                if (SubordinateId > 0)
                {
                    SubordinateProfile = await _profileService.GetProfileByIdAsync(SubordinateId);
                    if (SubordinateProfile != null)
                    {
                        // Auto-populate attendee email
                        SubordinateEmail = SubordinateProfile.Email;
                        // Update default subject
                        Subject = $"Enskilt möte: {CurrentProfile?.DisplayName} & {SubordinateProfile.DisplayName}";
                    }
                }
                else
                {
                    // Set default values like SessionCalendar
                    Subject = "Teammedlemsmöte";
                }

                // Set other defaults like SessionCalendar
                Location = "";
                Body = "Regelbundet teammedlemsmöte";
            }
            catch (Exception ex)
            {
                TestResult = $"Error loading profiles: {ex.Message}";
            }

            return Page();
        }

        public async System.Threading.Tasks.Task<IActionResult> OnPostAsync()
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/ScheduleMeeting" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            if (string.IsNullOrEmpty(Subject))
            {
                TestResult = "Please enter a meeting subject";
                return Page();
            }

            try
            {
                var service = EnterpriseSecureExchangeHelper.GetAuthenticatedService(HttpContext.Session);

                // Create the appointment
                var appointment = new Appointment(service);
                appointment.Subject = Subject;
                appointment.Body = new MessageBody(BodyType.Text, Body);
                appointment.Location = Location;

                // Set start and end times
                var startDateTime = StartDate.Date + StartTime;
                appointment.Start = startDateTime;
                appointment.End = startDateTime.AddMinutes(DurationMinutes);

                // Add attendee if provided
                var attendees = new List<string>();

                if (!string.IsNullOrEmpty(SubordinateEmail))
                {
                    appointment.RequiredAttendees.Add(SubordinateEmail);
                    attendees.Add(SubordinateEmail);
                }

                if (!string.IsNullOrEmpty(AttendeeEmail))
                {
                    appointment.RequiredAttendees.Add(AttendeeEmail);
                    attendees.Add(AttendeeEmail);
                }

                // Save the appointment to Exchange
                appointment.Save(SendInvitationsMode.SendToAllAndSaveCopy);

                // Create our local meeting object
                var meeting = new Meeting
                {
                    ExchangeId = appointment.Id.UniqueId,
                    ManagerId = ManagerId,
                    SubordinateId = SubordinateId,
                    Subject = Subject,
                    Start = startDateTime,
                    End = startDateTime.AddMinutes(DurationMinutes),
                    Location = string.IsNullOrEmpty(Location) ? "Ospecificerad" : Location,
                    Body = Body,
                    Attendees = attendees, // This will automatically convert to JSON
                    CreatedBy = CurrentUsername ?? "Unknown"
                };

                // Save to our database
                var savedMeeting = await _meetingService.AddMeetingAsync(meeting);

                TestSuccess = true;
                TestResult = $"✅ Meeting created and saved to database!\n\n" +
                           $"Subject: {Subject}\n" +
                           $"Start: {startDateTime:yyyy-MM-dd HH:mm}\n" +
                           $"Duration: {DurationMinutes} minutes\n" +
                           $"Location: {Location}\n" +
                           $"Attendees: {(attendees.Any() ? string.Join(", ", attendees) : "None")}\n" +
                           $"Manager ID: {ManagerId}\n" +
                           $"Subordinate ID: {SubordinateId}\n" +
                           $"Exchange ID: {appointment.Id.UniqueId}\n" +
                           $"Database ID: {savedMeeting.Id}";

                ErrorDetails = null;

                // Reset form to initial state for next meeting
                if (SubordinateProfile != null && CurrentProfile != null)
                {
                    Subject = $"Enskil möte: {CurrentProfile.DisplayName} & {SubordinateProfile.DisplayName}";
                }
                else
                {
                    Subject = "Enskil möte:";
                }
                AttendeeEmail = "";
                Location = "";
                Body = "Regelbundet teammedlemsmöte";
                StartDate = DateTime.Today.AddDays(1);
                StartTime = new TimeSpan(9, 0, 0);
                DurationMinutes = 20;
                // Keep ManagerId and SubordinateId as they were
            }
            catch (UnauthorizedAccessException)
            {
                EnterpriseSecureExchangeHelper.ClearCredentials(HttpContext.Session);
                return RedirectToPage("/Login", new { returnUrl = "/ScheduleMeeting" });
            }
            catch (Exception ex)
            {
                TestSuccess = false;
                TestResult = "❌ Failed to create meeting";
                ErrorDetails = $"Error: {ex.GetType().Name}\nMessage: {ex.Message}";

                // Add inner exception details
                if (ex.InnerException != null)
                {
                    ErrorDetails += $"\n\nInner Exception: {ex.InnerException.GetType().Name}\nInner Message: {ex.InnerException.Message}";
                }
            }

            return Page();
        }
    }
}