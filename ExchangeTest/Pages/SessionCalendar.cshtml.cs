using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Exchange.WebServices.Data;
using ExchangeTest.Models;
using ExchangeTest.Services;

namespace ExchangeTest.Pages
{
    public class SessionCalendarModel : PageModel
    {
        private readonly MeetingService _meetingService;

        public SessionCalendarModel(MeetingService meetingService)
        {
            _meetingService = meetingService;
        }

        [BindProperty]
        public string Subject { get; set; } = "";

        [BindProperty]
        public DateTime StartDate { get; set; } = DateTime.Today.AddDays(1);

        [BindProperty]
        public TimeSpan StartTime { get; set; } = new TimeSpan(9, 0, 0);

        [BindProperty]
        public int DurationMinutes { get; set; } = 60;

        [BindProperty]
        public string Location { get; set; } = "";

        [BindProperty]
        public string Body { get; set; } = "";

        [BindProperty]
        public string AttendeeEmail { get; set; } = "";

        public string? CurrentUsername { get; set; }
        public string? TestResult { get; set; }
        public bool TestSuccess { get; set; }
        public string? ErrorDetails { get; set; }

        public IActionResult OnGet()
        {
            // ONLY CHANGE: Use new secure helper instead of old ExchangeHelper
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/SessionCalendar" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            // Set default values
            Subject = "Team Meeting";
            Location = "Conference Room A";
            Body = "Regular team meeting to discuss project updates";

            return Page();
        }

        public async System.Threading.Tasks.Task<IActionResult> OnPostAsync()
        {
            // ONLY CHANGE: Use new secure helper instead of old ExchangeHelper
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/SessionCalendar" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            if (string.IsNullOrEmpty(Subject))
            {
                TestResult = "Please enter a meeting subject";
                return Page();
            }

            try
            {
                // ONLY CHANGE: Use new secure helper to get service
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
                    Subject = Subject,
                    Start = startDateTime,
                    End = startDateTime.AddMinutes(DurationMinutes),
                    Location = Location,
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
                           $"Exchange ID: {appointment.Id.UniqueId}\n" +
                           $"Database ID: {savedMeeting.Id}";

                ErrorDetails = null;

                // Clear form for next meeting
                Subject = "";
                Location = "";
                Body = "";
                AttendeeEmail = "";
                StartDate = DateTime.Today.AddDays(1);
                StartTime = new TimeSpan(9, 0, 0);
                DurationMinutes = 60;
            }
            catch (UnauthorizedAccessException)
            {
                // ONLY CHANGE: Use new secure helper for cleanup
                EnterpriseSecureExchangeHelper.ClearCredentials(HttpContext.Session);
                return RedirectToPage("/Login", new { returnUrl = "/SessionCalendar" });
            }
            catch (Exception ex)
            {
                TestSuccess = false;
                TestResult = "❌ Failed to create meeting";
                ErrorDetails = $"Error: {ex.GetType().Name}\nMessage: {ex.Message}";
            }

            return Page();
        }
    }
}