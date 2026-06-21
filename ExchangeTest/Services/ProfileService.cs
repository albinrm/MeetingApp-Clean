using ExchangeTest.Models;
using ExchangeTest.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Exchange.WebServices.Data;

namespace ExchangeTest.Services
{
    public class ProfileService
    {
        private readonly AppDbContext _context;
        private readonly ILogger<ProfileService> _logger;

        public ProfileService(AppDbContext context, ILogger<ProfileService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task<Profile?> GetProfileByEmailAsync(string email)
        {
            return await _context.Profiles
                .FirstOrDefaultAsync(p => p.Email.ToLower() == email.ToLower());
        }

        public async Task<Profile?> GetProfileByIdAsync(int id)
        {
            return await _context.Profiles.FindAsync(id);
        }

        public async Task<Profile> CreateOrUpdateProfileAsync(string usernameOrEmail, ExchangeService exchangeService)
        {
            try
            {
                var userInfo = GetUserInfoFromExchange(exchangeService, usernameOrEmail);

                string email = userInfo.Email;
                string firstName = userInfo.FirstName;
                string lastName = userInfo.LastName;

                // Fallback: if no email found,
                if (string.IsNullOrEmpty(email))
                {
                    _logger.LogError("Failed to retrieve email address from Exchange for user: {UsernameOrEmail}. This indicates an Exchange connectivity or configuration issue.", usernameOrEmail);
                    throw new InvalidOperationException($"Unable to retrieve email address from Exchange for user '{usernameOrEmail}'. Please check Exchange connectivity and user permissions.");
                }


                // Check if profile already exists
                var existingProfile = await GetProfileByEmailAsync(email);

                if (existingProfile != null)
                {
                    // Update existing profile with any new info we got
                    bool updated = false;

                    if (!string.IsNullOrEmpty(firstName) && existingProfile.FirstName != firstName)
                    {
                        existingProfile.FirstName = firstName;
                        updated = true;
                    }

                    if (!string.IsNullOrEmpty(lastName) && existingProfile.LastName != lastName)
                    {
                        existingProfile.LastName = lastName;
                        updated = true;
                    }

                    if (updated)
                    {
                        _context.Profiles.Update(existingProfile);
                        await _context.SaveChangesAsync();
                        _logger.LogInformation("Updated existing profile for user: {Email}", email);
                    }

                    return existingProfile;
                }
                else
                {
                    // Create new profile
                    var newProfile = new Profile
                    {
                        Email = email,
                        FirstName = firstName,
                        LastName = lastName,
                        CreatedAt = DateTime.UtcNow
                    };

                    _context.Profiles.Add(newProfile);
                    await _context.SaveChangesAsync();

                    _logger.LogInformation("Created new profile for user: {Email} - {FirstName} {LastName}",
                        email, firstName, lastName);
                    return newProfile;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating/updating profile for user: {UsernameOrEmail}", usernameOrEmail);
                throw;
            }
        }

        private UserExchangeInfo GetUserInfoFromExchange(ExchangeService service, string usernameOrEmail)
        {
            _logger.LogInformation("=== DEBUGGING EMAIL DETECTION ===");
            _logger.LogInformation("Input: {UsernameOrEmail}", usernameOrEmail);

            // Method 1: Try ConvertId (most reliable according to Stack Overflow)
            var result = TryGetCurrentUserWithConvertId(service);
            if (!string.IsNullOrEmpty(result.Email))
            {
                _logger.LogInformation("✅ Method 1 (ConvertId) succeeded: {Email}", result.Email);
                return result;
            }

            _logger.LogWarning("❌ All methods failed to get email from Exchange");
            return new UserExchangeInfo();
        }

        private UserExchangeInfo TryGetCurrentUserWithConvertId(ExchangeService service)
        {
            try
            {
                _logger.LogDebug("Trying ConvertId method to get current user...");

                // Bind to the user's inbox
                var inbox = Folder.Bind(service, WellKnownFolderName.Inbox);

                // Use ConvertId with a dummy mailbox - Exchange will return the actual SMTP address
                var alternateId = new AlternateId(IdFormat.EwsId, inbox.Id.UniqueId, "dummy@domain.com");
                var response = service.ConvertId(alternateId, IdFormat.EwsId);

                var convertedId = (AlternateId)response;
                var emailAddress = convertedId.Mailbox;

                _logger.LogDebug("ConvertId returned mailbox: {Mailbox}", emailAddress ?? "NULL");

                if (!string.IsNullOrEmpty(emailAddress) && emailAddress.Contains("@"))
                {
                    _logger.LogInformation("ConvertId method found email: {Email}", emailAddress);

                    // Now try to resolve this email for name information
                    try
                    {
                        var resolutions = service.ResolveName(emailAddress, ResolveNameSearchLocation.DirectoryOnly, true);
                        if (resolutions.Count > 0)
                        {
                            return ExtractUserInfoFromResolution(resolutions[0], "ConvertId+ResolveName");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to resolve email from ConvertId");
                    }

                    // Fallback: return just the email
                    return new UserExchangeInfo
                    {
                        Email = emailAddress,
                        FirstName = "",
                        LastName = ""
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ConvertId method failed");
            }

            return new UserExchangeInfo();
        }

        private UserExchangeInfo ExtractUserInfoFromResolution(NameResolution resolution, string method)
        {
            var contact = resolution.Contact;
            if (contact == null)
            {
                _logger.LogDebug("No contact info in resolution from {Method}", method);
                return new UserExchangeInfo();
            }

            // Debug: Log ALL email addresses we find
            _logger.LogInformation("=== EMAIL ADDRESSES FOUND via {Method} ===", method);

            string primaryEmail = "";
            var allEmails = new List<string>();

            if (contact.EmailAddresses != null)
            {
                var candidateEmails = new List<string>();

                // Try the three main email address keys
                var emailKeys = new[]
                {
            EmailAddressKey.EmailAddress1,
            EmailAddressKey.EmailAddress2,
            EmailAddressKey.EmailAddress3
        };

                foreach (var key in emailKeys)
                {
                    if (contact.EmailAddresses.TryGetValue(key, out EmailAddress emailAddress))
                    {
                        var emailAddr = emailAddress?.Address;
                        if (!string.IsNullOrEmpty(emailAddr))
                        {
                            allEmails.Add($"{key}: {emailAddr}");

                            // Only consider real email addresses (not X400/X500 routing addresses)
                            if (emailAddr.Contains("@") && !emailAddr.ToLower().Contains("x400:") && !emailAddr.ToLower().Contains("x500:"))
                            {
                                candidateEmails.Add(emailAddr);
                            }
                        }
                    }
                }

                // Email selection with improved priority
                primaryEmail = candidateEmails
                    .OrderBy(email => GetEmailPriority(email))
                    .FirstOrDefault() ?? "";

                // Clean up the selected email (remove smtp: prefix)
                if (!string.IsNullOrEmpty(primaryEmail))
                {
                    var originalEmail = primaryEmail;
                    if (primaryEmail.ToLower().StartsWith("smtp:"))
                    {
                        primaryEmail = primaryEmail.Substring(5);
                    }

                    if (originalEmail != primaryEmail)
                    {
                        _logger.LogDebug("Cleaned email from '{Original}' to '{Clean}'", originalEmail, primaryEmail);
                    }
                }
            }

            _logger.LogInformation("All email addresses: {AllEmails}", string.Join(", ", allEmails));
            _logger.LogInformation("Selected primary email: {PrimaryEmail}", primaryEmail);

            // Debug: Log all available contact properties
            _logger.LogInformation("=== CONTACT PROPERTIES DEBUG ===");
            _logger.LogInformation("DisplayName: '{DisplayName}'", contact.DisplayName ?? "NULL");
            _logger.LogInformation("GivenName: '{GivenName}'", contact.GivenName ?? "NULL");
            _logger.LogInformation("Surname: '{Surname}'", contact.Surname ?? "NULL");

            // Try alternative name properties
            try
            {
                if (contact.CompleteName != null)
                {
                    _logger.LogInformation("CompleteName.FullName: '{FullName}'", contact.CompleteName.FullName ?? "NULL");
                    _logger.LogInformation("CompleteName.GivenName: '{GivenName}'", contact.CompleteName.GivenName ?? "NULL");
                    _logger.LogInformation("CompleteName.Surname: '{Surname}'", contact.CompleteName.Surname ?? "NULL");
                }
                else
                {
                    _logger.LogInformation("CompleteName: NULL");
                }
            }
            catch (Exception ex)
            {
                _logger.LogInformation("CompleteName access failed: {Error}", ex.Message);
            }

            // Get names
            var firstName = contact.GivenName ?? "";
            var lastName = contact.Surname ?? "";
            var displayName = contact.DisplayName ?? "";

            // If no first/last name, try to parse display name
            if (string.IsNullOrEmpty(firstName) && !string.IsNullOrEmpty(displayName))
            {
                var nameParts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (nameParts.Length > 0) firstName = nameParts[0];
                if (nameParts.Length > 1) lastName = nameParts[nameParts.Length - 1];
            }

            _logger.LogInformation("Names - Display: '{DisplayName}', First: '{FirstName}', Last: '{LastName}'",
                displayName, firstName, lastName);

            return new UserExchangeInfo
            {
                Email = primaryEmail,
                FirstName = firstName,
                LastName = lastName
            };
        }

        private int GetEmailPriority(string email)
        {
            // Lower number = higher priority
            if (string.IsNullOrEmpty(email)) return 999;

            // Remove SMTP: prefix for comparison
            var cleanEmail = email.ToLower();
            if (cleanEmail.StartsWith("smtp:"))
            {
                cleanEmail = cleanEmail.Substring(5);
            }

            // Only accept @europeiskamotor.se emails
            if (!cleanEmail.EndsWith("@europeiskamotor.se")) return 999;

            // Extract the local part (before @)
            var localPart = cleanEmail.Split('@')[0];

            // Priority 1: Full name format (contains dots) - e.g., albin.ramsinmeyer
            if (localPart.Contains(".")) return 1;

            // Priority 2: Username format (no dots) - e.g., 350alrm
            return 2;
        }

        public async Task<Profile> CreateProfileByEmailAsync(string email, string firstName = "", string lastName = "")
        {
            var existingProfile = await GetProfileByEmailAsync(email);

            if (existingProfile != null)
            {
                bool updated = false;

                if (!string.IsNullOrEmpty(firstName) && existingProfile.FirstName != firstName)
                {
                    existingProfile.FirstName = firstName;
                    updated = true;
                }

                if (!string.IsNullOrEmpty(lastName) && existingProfile.LastName != lastName)
                {
                    existingProfile.LastName = lastName;
                    updated = true;
                }

                if (updated)
                {
                    _context.Profiles.Update(existingProfile);
                    await _context.SaveChangesAsync();
                }

                return existingProfile;
            }

            var newProfile = new Profile
            {
                Email = email,
                FirstName = firstName,
                LastName = lastName,
                CreatedAt = DateTime.UtcNow
            };

            _context.Profiles.Add(newProfile);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Created profile by email for user: {Email} - {FirstName} {LastName}",
                email, firstName, lastName);
            return newProfile;
        }

        public async Task<List<Profile>> GetAllProfilesAsync()
        {
            return await _context.Profiles
                .OrderBy(p => p.LastName)
                .ThenBy(p => p.FirstName)
                .ThenBy(p => p.Email)
                .ToListAsync();
        }

        public async Task<bool> DeleteProfileAsync(int profileId)
        {
            var profile = await _context.Profiles.FindAsync(profileId);
            if (profile == null) return false;

            _context.Profiles.Remove(profile);
            await _context.SaveChangesAsync();
            return true;
        }
    }

    // Helper class for Exchange user info
    public class UserExchangeInfo
    {
        public string Email { get; set; } = "";
        public string FirstName { get; set; } = "";
        public string LastName { get; set; } = "";
    }
}