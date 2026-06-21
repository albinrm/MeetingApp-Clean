using ExchangeTest.Data;
using ExchangeTest.Extensions;
using ExchangeTest.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExchangeTest.Pages
{
    public class RecordMeetingModel : PageModel
    {
        private readonly AudioRecordingService _audioRecordingService;
        private readonly MeetingService _meetingService;
        private readonly ProfileService _profileService;
        private readonly AppDbContext _context;
        private readonly SubordinateService _subordinateService;

        public RecordMeetingModel(
            AudioRecordingService audioRecordingService,
            MeetingService meetingService,
            ProfileService profileService,
            AppDbContext context,
            SubordinateService subordinateService)
        {
            _audioRecordingService = audioRecordingService;
            _meetingService = meetingService;
            _profileService = profileService;
            _context = context;
            _subordinateService = subordinateService;
        }

        [BindProperty(SupportsGet = true)]
        public int SubordinateId { get; set; }

        [BindProperty]
        public string Subject { get; set; } = "";

        [BindProperty]
        public string Notes { get; set; } = "";

        [BindProperty]
        public string TranscriptionLanguage { get; set; } = "sv-SE";

        [BindProperty]
        public bool HasRecording { get; set; }

        [BindProperty]
        public string RecordingData { get; set; } = "";

        public string? SubordinateName { get; set; }
        public string? SubordinateFirstName { get; set; }
        public string? CurrentUsername { get; set; }
        public string? ErrorMessage { get; set; }
        public string? SuccessMessage { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = $"/RecordMeeting?SubordinateId={SubordinateId}" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            if (SubordinateId > 0)
            {
                var currentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (currentProfile == null || !await _subordinateService.IsTransitiveSubordinateOfAsync(currentProfile.Id, SubordinateId))
                {
                    return RedirectToPage("/Subordinates");
                }

                var subordinate = await _profileService.GetProfileByIdAsync(SubordinateId);
                if (subordinate != null)
                {
                    SubordinateName = subordinate.DisplayName;
                    SubordinateFirstName = !string.IsNullOrEmpty(subordinate.FirstName)
                        ? subordinate.FirstName
                        : subordinate.Email.Split('@')[0]; // Fallback to email prefix
                }
                else
                {
                    SubordinateName = "Okänd";
                    SubordinateFirstName = "Okänd";
                }
            }

            return Page();
        }

        public async Task<IActionResult> OnPostCompleteMeetingAsync()
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login");
            }

            try
            {
                var currentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (currentProfile == null)
                {
                    ErrorMessage = "Kunde inte ladda din profil.";
                    return Page();
                }

                if (!await _subordinateService.IsTransitiveSubordinateOfAsync(currentProfile.Id, SubordinateId))
                {
                    return RedirectToPage("/Subordinates");
                }

                // 1. Create CompletedMeeting with manual notes
                var completedMeeting = new Models.CompletedMeeting
                {
                    ManagerId = currentProfile.Id,
                    SubordinateId = SubordinateId,
                    MeetingDate = DateTime.Now,
                    Subject = Subject,
                    Notes = Notes,
                    CreatedBy = CurrentUsername ?? "Okänd"
                };

                _context.CompletedMeetings.Add(completedMeeting);
                await _context.SaveChangesAsync();

                // 2. If there's a recording, process it
                if (HasRecording && !string.IsNullOrEmpty(RecordingData))
                {
                    await ProcessRecordingAsync(completedMeeting.Id);
                }

                SuccessMessage = "Mötet har sparats! " +
                    (HasRecording ? "Ljudtranskribering bearbetas i bakgrunden." : "");

                // Reset form
                Subject = "";
                Notes = "";
                HasRecording = false;
                RecordingData = "";

                return Page();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Fel vid sparande av möte: {ex.Message}";
                return Page();
            }
        }

        private async Task ProcessRecordingAsync(int completedMeetingId)
        {
            try
            {
                // Convert base64 back to stream
                var base64Data = RecordingData.Split(',')[1]; // Remove data:audio/webm;base64, prefix
                var audioBytes = Convert.FromBase64String(base64Data);
                var audioStream = new MemoryStream(audioBytes);

                // Start recording in database
                var recordingId = await _audioRecordingService.StartRecordingAsync(completedMeetingId);

                // Upload audio with language info
                await _audioRecordingService.UploadAudioAsync(recordingId, audioStream, "recording.webm", TranscriptionLanguage);
            }
            catch (Exception ex)
            {
                // Log error but don't fail the meeting creation
                Console.WriteLine($"Recording processing failed: {ex.Message}");
            }
        }

        // Keep existing method for loading subordinate name on page refresh
        private async Task LoadSubordinateNameAsync()
        {
            if (SubordinateId > 0)
            {
                var subordinate = await _profileService.GetProfileByIdAsync(SubordinateId);
                if (subordinate != null)
                {
                    SubordinateName = subordinate.DisplayName;
                    SubordinateFirstName = !string.IsNullOrEmpty(subordinate.FirstName)
                        ? subordinate.FirstName
                        : subordinate.Email.Split('@')[0];
                }
                else
                {
                    SubordinateName = "Okänd";
                    SubordinateFirstName = "Okänd";
                }
            }
        }
    }
}