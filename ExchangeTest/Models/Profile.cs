using System.ComponentModel.DataAnnotations;

namespace ExchangeTest.Models
{
    public class Profile
    {
        public int Id { get; set; }

        public string Email { get; set; } = ""; // Primary identifier

        public string FirstName { get; set; } = "";

        public string LastName { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Computed property for display name
        public string DisplayName =>
            !string.IsNullOrEmpty(FirstName) || !string.IsNullOrEmpty(LastName)
                ? $"{FirstName} {LastName}".Trim()
                : Email.Split('@')[0];

        public string FullNameOrEmail =>
            !string.IsNullOrEmpty(FirstName) && !string.IsNullOrEmpty(LastName)
                ? $"{FirstName} {LastName}"
                : Email;
    }

    public class ManagerSubordinate
    {
        [Key]
        public int Id { get; set; }

        public int ManagerId { get; set; }
        public int SubordinateId { get; set; }

        public int MeetingIntervalDays { get; set; } = 30; // Default 30 days

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public bool IsActive { get; set; } = true;
    }
}