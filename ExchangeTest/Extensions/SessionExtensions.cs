using ExchangeTest.Models;
using ExchangeTest.Services;

namespace ExchangeTest.Extensions
{
    public static class SessionExtensions
    {
        private const string PROFILE_ID_KEY = "CurrentProfileId";
        private const string USER_EMAIL_KEY = "CurrentUserEmail";
        private const string USER_DISPLAY_NAME_KEY = "CurrentUserDisplayName";

        public static int? GetCurrentProfileId(this ISession session)
        {
            return session.GetInt32(PROFILE_ID_KEY);
        }

        public static void SetCurrentProfileId(this ISession session, int profileId)
        {
            session.SetInt32(PROFILE_ID_KEY, profileId);
        }

        public static string? GetCurrentUserEmail(this ISession session)
        {
            return session.GetString(USER_EMAIL_KEY);
        }

        public static void SetCurrentUserEmail(this ISession session, string email)
        {
            session.SetString(USER_EMAIL_KEY, email);
        }
        public static string? GetCurrentUserDisplayName(this ISession session)
        {
            return session.GetString(USER_DISPLAY_NAME_KEY);
        }

        public static void SetCurrentUserDisplayName(this ISession session, string displayName)
        {
            session.SetString(USER_DISPLAY_NAME_KEY, displayName);
        }

        public static async Task<Profile?> GetCurrentProfileAsync(this ISession session, ProfileService profileService)
        {
            // Try to get by profile ID first (fastest)
            var profileId = session.GetCurrentProfileId();
            if (profileId.HasValue)
            {
                var profile = await profileService.GetProfileByIdAsync(profileId.Value);
                if (profile != null) return profile;
            }

            // Fallback: get by email
            var email = session.GetCurrentUserEmail();
            if (!string.IsNullOrEmpty(email))
            {
                var profile = await profileService.GetProfileByEmailAsync(email);
                if (profile != null)
                {
                    // Update session with correct profile ID
                    session.SetCurrentProfileId(profile.Id);
                    return profile;
                }
            }

            return null;
        }

        public static void ClearProfileData(this ISession session)
        {
            session.Remove(PROFILE_ID_KEY);
            session.Remove(USER_EMAIL_KEY);
            session.Remove(USER_DISPLAY_NAME_KEY);
        }
    }
}