using ExchangeTest.Data;
using ExchangeTest.Extensions;
using ExchangeTest.Models;
using ExchangeTest.Services;
using ExchangeTest;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace ExchangeTest.Pages
{
    public class AddSubordinateModel : PageModel
    {
        private readonly AppDbContext _context;
        private readonly ProfileService _profileService;
        private readonly ILogger<AddSubordinateModel> _logger;

        public static readonly int[] IntervalOptions = { 30, 45, 60 };


        public AddSubordinateModel(AppDbContext context, ProfileService profileService, ILogger<AddSubordinateModel> logger)
        {
            _context = context;
            _profileService = profileService;
            _logger = logger;
        }

        [BindProperty]
        public AddSubordinateRequest Request { get; set; } = new();

        public string? ErrorMessage { get; set; }
        public string? SuccessMessage { get; set; }
        public Profile? CurrentProfile { get; set; }
        public string CurrentUsername { get; set; } = "";
        public List<SubordinateInfo> CurrentSubordinates { get; set; } = new();

        public class SubordinateInfo
        {
            public int Id { get; set; }
            public string Email { get; set; } = "";
            public string Name { get; set; } = "";
            public int MeetingIntervalDays { get; set; }
            public DateTime CreatedAt { get; set; }
        }

        public class AddSubordinateRequest
        {
            [Required(ErrorMessage = "E-postadress krävs")]
            [EmailAddress(ErrorMessage = "Vänligen ange en giltig e-postadress")]
            [Display(Name = "Teammedlems e-post")]
            public string Email { get; set; } = "";

            [Required(ErrorMessage = "Mötesintervall krävs")]
            [Display(Name = "Mötesintervall")]
            public int MeetingIntervalDays { get; set; } = 30;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/AddSubordinate" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            // Initialize the request object
            Request = new AddSubordinateRequest { MeetingIntervalDays = 30 };

            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    ErrorMessage = $"Could not load profile for user: {CurrentUsername}. Please log out and log back in.";
                    _logger.LogWarning("Profile not found for authenticated user: {Username}", CurrentUsername);
                }
                else
                {
                    await LoadCurrentSubordinatesAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading current profile for user {Username}", CurrentUsername);
                ErrorMessage = $"Error loading your profile: {ex.Message}";
            }

            return Page();
        }



        private async Task LoadCurrentSubordinatesAsync()
        {
            if (CurrentProfile == null) return;

            // Get the raw data first
            var subordinateData = await (from ms in _context.ManagerSubordinates
                                         join p in _context.Profiles on ms.SubordinateId equals p.Id
                                         where ms.ManagerId == CurrentProfile.Id && ms.IsActive
                                         select new
                                         {
                                             Id = ms.SubordinateId,
                                             Email = p.Email,
                                             FirstName = p.FirstName,
                                             LastName = p.LastName,
                                             MeetingIntervalDays = ms.MeetingIntervalDays,
                                             CreatedAt = ms.CreatedAt
                                         })
                                       .ToListAsync();

            // Process the display names in memory
            CurrentSubordinates = subordinateData.Select(s => new SubordinateInfo
            {
                Id = s.Id,
                Email = s.Email,
                Name = GetDisplayNameFromParts(s.FirstName, s.LastName, s.Email),
                MeetingIntervalDays = s.MeetingIntervalDays,
                CreatedAt = s.CreatedAt
            })
            .OrderBy(s => s.Name)
            .ToList();
        }

        private string GetDisplayNameFromParts(string firstName, string lastName, string email)
        {
            if (!string.IsNullOrEmpty(firstName) || !string.IsNullOrEmpty(lastName))
            {
                return $"{firstName} {lastName}".Trim();
            }
            return email.Split('@')[0]; // Use email prefix as fallback
        }

        public async Task<IActionResult> OnPostAsync()
        {
            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            if (!ModelState.IsValid)
            {
                // Load the current profile even if validation failed
                try
                {
                    CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                    await LoadCurrentSubordinatesAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error loading profile during validation failure for user {Username}", CurrentUsername);
                }
                return Page();
            }

            try
            {
                // Load current user profile
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    ErrorMessage = "Could not load your profile. Please log in again.";
                    return Page();
                }

                // Find the subordinate profile by email
                var subordinateProfile = await _context.Profiles
                    .FirstOrDefaultAsync(p => p.Email.ToLower() == Request.Email.ToLower());

                if (subordinateProfile == null)
                {
                    ErrorMessage = $"No user found with email address '{Request.Email}'. Make sure they have created an account first.";
                    return Page();
                }

                // Check if they're trying to add themselves
                if (subordinateProfile.Id == CurrentProfile.Id)
                {
                    ErrorMessage = "You cannot add yourself as a subordinate.";
                    return Page();
                }

                // Check if the relationship already exists
                var existingRelationship = await _context.ManagerSubordinates
                    .FirstOrDefaultAsync(ms => ms.ManagerId == CurrentProfile.Id &&
                                             ms.SubordinateId == subordinateProfile.Id);

                if (existingRelationship != null)
                {
                    if (existingRelationship.IsActive)
                    {
                        ErrorMessage = $"{GetDisplayNameFromParts(subordinateProfile.FirstName, subordinateProfile.LastName, subordinateProfile.Email)} is already your subordinate.";
                        return Page();
                    }
                    else
                    {
                        // Reactivate the relationship
                        existingRelationship.IsActive = true;
                        existingRelationship.MeetingIntervalDays = Request.MeetingIntervalDays;
                        await _context.SaveChangesAsync();

                        SuccessMessage = $"Successfully reactivated {GetDisplayNameFromParts(subordinateProfile.FirstName, subordinateProfile.LastName, subordinateProfile.Email)} as your subordinate with {Request.MeetingIntervalDays}-day meeting intervals.";
                        _logger.LogInformation("Manager {ManagerId} reactivated subordinate {SubordinateId}",
                            CurrentProfile.Id, subordinateProfile.Id);
                    }
                }
                else
                {
                    // Create new relationship
                    var newRelationship = new ManagerSubordinate
                    {
                        ManagerId = CurrentProfile.Id,
                        SubordinateId = subordinateProfile.Id,
                        MeetingIntervalDays = Request.MeetingIntervalDays,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    _context.ManagerSubordinates.Add(newRelationship);
                    await _context.SaveChangesAsync();

                    SuccessMessage = $"Successfully added {GetDisplayNameFromParts(subordinateProfile.FirstName, subordinateProfile.LastName, subordinateProfile.Email)} as your subordinate with {Request.MeetingIntervalDays}-day meeting intervals.";
                    _logger.LogInformation("Manager {ManagerId} added new subordinate {SubordinateId}",
                        CurrentProfile.Id, subordinateProfile.Id);
                }

                // Clear the form on success
                Request = new AddSubordinateRequest { MeetingIntervalDays = 30 };
                ModelState.Clear(); // Clear validation state

                // Reload subordinates list
                await LoadCurrentSubordinatesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding subordinate for manager {ManagerId}", CurrentProfile?.Id);
                ErrorMessage = $"An error occurred while adding the subordinate: {ex.Message}";

                // Still load subordinates even if add failed
                try
                {
                    await LoadCurrentSubordinatesAsync();
                }
                catch { } // Ignore errors when loading for display
            }

            return Page();
        }

        public async Task<IActionResult> OnPostRemoveAsync(int subordinateId)
        {
            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            // Initialize the Request object to avoid validation errors on the main form
            Request = new AddSubordinateRequest { MeetingIntervalDays = 30 };

            // Clear any ModelState errors that might exist
            ModelState.Clear();

            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    ErrorMessage = "Could not load your profile. Please log in again.";
                    await LoadCurrentSubordinatesAsync();
                    return Page();
                }

                // Find the relationship
                var relationship = await _context.ManagerSubordinates
                    .FirstOrDefaultAsync(ms => ms.ManagerId == CurrentProfile.Id &&
                                             ms.SubordinateId == subordinateId &&
                                             ms.IsActive);

                if (relationship == null)
                {
                    ErrorMessage = "Team member relationship not found.";
                }
                else
                {
                    // Get the subordinate's profile for the success message
                    var subordinateProfile = await _context.Profiles
                        .FirstOrDefaultAsync(p => p.Id == subordinateId);

                    // Deactivate the relationship
                    relationship.IsActive = false;
                    await _context.SaveChangesAsync();

                    var subordinateName = subordinateProfile != null ?
                        GetDisplayNameFromParts(subordinateProfile.FirstName, subordinateProfile.LastName, subordinateProfile.Email) :
                        "Team member";
                    SuccessMessage = $"Successfully removed {subordinateName} from your team.";
                    _logger.LogInformation("Manager {ManagerId} removed subordinate {SubordinateId}",
                        CurrentProfile.Id, subordinateId);
                }

                await LoadCurrentSubordinatesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error removing subordinate {SubordinateId} for manager {ManagerId}",
                    subordinateId, CurrentProfile?.Id);
                ErrorMessage = $"An error occurred while removing the team member: {ex.Message}";

                // Still try to load subordinates for display
                try
                {
                    await LoadCurrentSubordinatesAsync();
                }
                catch { }
            }

            return Page();
        }
        public async Task<IActionResult> OnPostChangeIntervalAsync(int subordinateId, int newIntervalDays)
        {
            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            // Initialize the Request object to avoid validation errors on the main form
            Request = new AddSubordinateRequest { MeetingIntervalDays = 30 };

            // Clear any ModelState errors that might exist
            ModelState.Clear();

            // Validate the new interval value
            if (!IntervalOptions.Contains(newIntervalDays))
            {
                ErrorMessage = $"Ogiltigt mötesintervall. Välj {string.Join(", ", IntervalOptions)} dagar.";
                await LoadCurrentSubordinatesAsync();
                return Page();
            }

            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    ErrorMessage = "Could not load your profile. Please log in again.";
                    await LoadCurrentSubordinatesAsync();
                    return Page();
                }

                // Find the relationship
                var relationship = await _context.ManagerSubordinates
                    .FirstOrDefaultAsync(ms => ms.ManagerId == CurrentProfile.Id &&
                                             ms.SubordinateId == subordinateId &&
                                             ms.IsActive);

                if (relationship == null)
                {
                    ErrorMessage = "Teammedlem relation hittades inte.";
                }
                else
                {
                    // Get the subordinate's profile for the success message
                    var subordinateProfile = await _context.Profiles
                        .FirstOrDefaultAsync(p => p.Id == subordinateId);

                    var oldInterval = relationship.MeetingIntervalDays;

                    // Update the meeting interval
                    relationship.MeetingIntervalDays = newIntervalDays;
                    await _context.SaveChangesAsync();

                    var subordinateName = subordinateProfile != null ?
                        GetDisplayNameFromParts(subordinateProfile.FirstName, subordinateProfile.LastName, subordinateProfile.Email) :
                        "Teammedlem";

                    SuccessMessage = $"Uppdaterade mötesintervallet för {subordinateName} från {oldInterval} dagar till {newIntervalDays} dagar.";

                    _logger.LogInformation("Manager {ManagerId} changed meeting interval for subordinate {SubordinateId} from {OldInterval} to {NewInterval} days",
                        CurrentProfile.Id, subordinateId, oldInterval, newIntervalDays);
                }

                await LoadCurrentSubordinatesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing meeting interval for subordinate {SubordinateId} for manager {ManagerId}",
                    subordinateId, CurrentProfile?.Id);
                ErrorMessage = $"Ett fel uppstod vid ändring av mötesintervallet: {ex.Message}";

                // Still try to load subordinates for display
                try
                {
                    await LoadCurrentSubordinatesAsync();
                }
                catch { }
            }

            return Page();
        }
    }
}