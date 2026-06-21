using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ExchangeTest.Models;
using ExchangeTest.Services;
using ExchangeTest.Extensions;
using ExchangeTest.Data;

namespace ExchangeTest.Pages
{
    public class SubordinatesModel : PageModel
    {
        private readonly AppDbContext _context;
        private readonly ProfileService _profileService;
        private readonly ILogger<SubordinatesModel> _logger;

        public SubordinatesModel(AppDbContext context, ProfileService profileService, ILogger<SubordinatesModel> logger)
        {
            _context = context;
            _profileService = profileService;
            _logger = logger;
        }

        public class SubordinateViewModel
        {
            public int Id { get; set; }
            public int SubordinateId { get; set; }
            public string SubordinateName { get; set; } = "";
            public string SubordinateEmail { get; set; } = "";
            public int MeetingIntervalDays { get; set; }
            public List<SubordinateViewModel> DirectReports { get; set; } = new List<SubordinateViewModel>();

            // Meeting properties
            public DateTime? LastMeetingDate { get; set; }
            public int? DaysSinceLastMeeting => LastMeetingDate.HasValue
                ? (int)(DateTime.Today - LastMeetingDate.Value).TotalDays
                : null;
            public DateTime? NextScheduledMeetingDate { get; set; }

            // NEW: Meeting compliance history (last 5 periods)
            public List<bool> MeetingComplianceHistory { get; set; } = new List<bool>();

            public bool IsMeetingOverdue()
            {
                if (!LastMeetingDate.HasValue)
                    return true;

                return (DateTime.Today - LastMeetingDate.Value).TotalDays > MeetingIntervalDays;
            }

            public List<MeetingInfo> DirectReportsMeetingInfo { get; set; } = new List<MeetingInfo>();
        }

        public class MeetingInfo
        {
            public string SubordinateName { get; set; } = "";
            public string SubordinateEmail { get; set; } = "";
            public DateTime? LastMeetingDate { get; set; }
            public int MeetingIntervalDays { get; set; }
            public int? DaysSinceLastMeeting => LastMeetingDate.HasValue
                ? (int)(DateTime.Today - LastMeetingDate.Value).TotalDays
                : null;
            public DateTime? NextScheduledMeetingDate { get; set; }

            // NEW: Meeting compliance history (last 5 periods)
            public List<bool> MeetingComplianceHistory { get; set; } = new List<bool>();

            public bool IsMeetingOverdue()
            {
                if (!LastMeetingDate.HasValue)
                    return true;

                return (DateTime.Today - LastMeetingDate.Value).TotalDays > MeetingIntervalDays;
            }
        }

        public List<SubordinateViewModel> Subordinates { get; set; } = new List<SubordinateViewModel>();
        public string? CurrentUsername { get; set; }
        public Profile? CurrentProfile { get; set; }
        public string? ErrorMessage { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/Subordinates" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            // Load current user profile
            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    ErrorMessage = "Could not load your profile. Please log in again.";
                    return Page();
                }

                await LoadSubordinatesAsync(CurrentProfile.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading subordinates for user {Username}", CurrentUsername);
                ErrorMessage = $"Error loading subordinates: {ex.Message}";
            }

            return Page();
        }

        private async Task LoadSubordinatesAsync(int managerId)
        {
            // Get direct subordinates (just the IDs and relationship data)
            var managerSubordinates = await _context.ManagerSubordinates
                .Where(ms => ms.ManagerId == managerId && ms.IsActive)
                .ToListAsync();

            // Get all subordinate profile IDs we need
            var subordinateIds = managerSubordinates.Select(ms => ms.SubordinateId).ToList();

            // Load all subordinate profiles in one query
            var subordinateProfiles = await _context.Profiles
                .Where(p => subordinateIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p);

            foreach (var ms in managerSubordinates)
            {
                // Skip if we can't find the profile
                if (!subordinateProfiles.TryGetValue(ms.SubordinateId, out var subordinateProfile))
                    continue;

                var subordinateViewModel = new SubordinateViewModel
                {
                    Id = ms.Id,
                    SubordinateId = ms.SubordinateId,
                    SubordinateName = GetProfileDisplayName(subordinateProfile),
                    SubordinateEmail = subordinateProfile.Email,
                    MeetingIntervalDays = ms.MeetingIntervalDays
                };

                // Get last completed meeting
                var lastMeeting = await _context.CompletedMeetings
                    .Where(m => m.ManagerId == managerId && m.SubordinateId == ms.SubordinateId)
                    .OrderByDescending(m => m.MeetingDate)
                    .FirstOrDefaultAsync();

                subordinateViewModel.LastMeetingDate = lastMeeting?.MeetingDate;

                // Calculate meeting compliance history (last 5 periods)
                subordinateViewModel.MeetingComplianceHistory = await CalculateMeetingComplianceAsync(
                    managerId, ms.SubordinateId, ms.MeetingIntervalDays);

                // Get next scheduled meeting
                var nextMeeting = await _context.Meetings
                    .Where(m => m.ManagerId == managerId &&
                           m.SubordinateId == ms.SubordinateId &&
                           m.Start >= DateTime.Today)
                    .OrderBy(m => m.Start)
                    .FirstOrDefaultAsync();

                subordinateViewModel.NextScheduledMeetingDate = nextMeeting?.Start;

                // Get direct reports (subordinates of this subordinate)
                var secondLevelReports = await _context.ManagerSubordinates
                    .Where(slr => slr.ManagerId == ms.SubordinateId && slr.IsActive)
                    .ToListAsync();

                if (secondLevelReports.Any())
                {
                    // Get second-level subordinate profile IDs
                    var secondLevelIds = secondLevelReports.Select(slr => slr.SubordinateId).ToList();

                    // Load second-level profiles
                    var secondLevelProfiles = await _context.Profiles
                        .Where(p => secondLevelIds.Contains(p.Id))
                        .ToDictionaryAsync(p => p.Id, p => p);

                    foreach (var slr in secondLevelReports)
                    {
                        if (!secondLevelProfiles.TryGetValue(slr.SubordinateId, out var secondLevelProfile))
                            continue;

                        // Get minimal meeting info for second level
                        var slLastMeeting = await _context.CompletedMeetings
                            .Where(m => m.ManagerId == ms.SubordinateId && m.SubordinateId == slr.SubordinateId)
                            .OrderByDescending(m => m.MeetingDate)
                            .FirstOrDefaultAsync();

                        var slNextMeeting = await _context.Meetings
                            .Where(m => m.ManagerId == ms.SubordinateId &&
                                   m.SubordinateId == slr.SubordinateId &&
                                   m.Start >= DateTime.Today)
                            .OrderBy(m => m.Start)
                            .FirstOrDefaultAsync();

                        subordinateViewModel.DirectReportsMeetingInfo.Add(new MeetingInfo
                        {
                            SubordinateName = GetProfileDisplayName(secondLevelProfile),
                            SubordinateEmail = secondLevelProfile.Email,
                            LastMeetingDate = slLastMeeting?.MeetingDate,
                            MeetingIntervalDays = slr.MeetingIntervalDays,
                            NextScheduledMeetingDate = slNextMeeting?.Start,
                            MeetingComplianceHistory = await CalculateMeetingComplianceAsync(
                                ms.SubordinateId, slr.SubordinateId, slr.MeetingIntervalDays)
                        });
                    }
                }

                Subordinates.Add(subordinateViewModel);
            }
        }

        private static string GetProfileDisplayName(Profile profile)
        {
            if (!string.IsNullOrEmpty(profile.FirstName) || !string.IsNullOrEmpty(profile.LastName))
            {
                return $"{profile.FirstName} {profile.LastName}".Trim();
            }

            return profile.Email.Split('@')[0]; // Use email prefix as fallback
        }

        private async Task<List<bool>> CalculateMeetingComplianceAsync(int managerId, int subordinateId, int intervalDays)
        {
            var compliance = new List<bool>();
            var today = DateTime.Today;

            // Check the last 5 meeting periods
            for (int period = 0; period < 5; period++)
            {
                var periodEndDate = today.AddDays(-period * intervalDays);
                var periodStartDate = periodEndDate.AddDays(-intervalDays + 1);

                // Check if there was a meeting in this period
                var hadMeeting = await _context.CompletedMeetings
                    .AnyAsync(cm => cm.ManagerId == managerId &&
                                  cm.SubordinateId == subordinateId &&
                                  cm.MeetingDate.Date >= periodStartDate &&
                                  cm.MeetingDate.Date <= periodEndDate);

                compliance.Add(hadMeeting);
            }

            return compliance; // Index 0 = most recent period, Index 4 = oldest period
        }

        public async Task<IActionResult> OnPostCompleteScheduledMeetingAsync(int scheduledMeetingId)
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login");
            }

            try
            {
                var scheduledMeeting = await _context.Meetings.FindAsync(scheduledMeetingId);
                if (scheduledMeeting == null)
                {
                    return NotFound();
                }

                // Mark as completed

                // Create completed meeting record
                var completedMeeting = new CompletedMeeting
                {
                    ManagerId = scheduledMeeting.ManagerId,
                    SubordinateId = scheduledMeeting.SubordinateId,
                    MeetingDate = scheduledMeeting.Start,
                    DurationMinutes = scheduledMeeting.DurationMinutes,
                    Subject = scheduledMeeting.Subject,
                    Location = scheduledMeeting.Location,
                    ExchangeMeetingId = scheduledMeeting.ExchangeId,
                    CreatedBy = CurrentUsername ?? "Unknown"
                };

                _context.CompletedMeetings.Add(completedMeeting);
                await _context.SaveChangesAsync();

                _logger.LogInformation("Completed scheduled meeting {MeetingId}", scheduledMeetingId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error completing scheduled meeting {MeetingId}", scheduledMeetingId);
                ErrorMessage = "Error completing meeting";
            }

            return RedirectToPage();
        }
    }
}