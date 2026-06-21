using System.ComponentModel.DataAnnotations;

namespace ExchangeTest.Models
{
    public class Meeting
    {
        [Key]
        public int Id { get; set; }  // Primary key for database
        public string ExchangeId { get; set; } = "";  // Exchange unique ID for syncing
        public int ManagerId { get; set; }  // ID of the manager who created this meeting   
        public int SubordinateId { get; set; }  // ID of the subordinate this meeting is for    
        public string Subject { get; set; } = "";
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public string Location { get; set; } = "";
        public string Body { get; set; } = "";
        public string AttendeesJson { get; set; } = "[]";  // Store as JSON string
        public string CreatedBy { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public DateTime LastSyncedAt { get; set; }
        public bool IsOutOfSync { get; set; } = false;  // True if Exchange version differs

        // Exchange sync properties
        public DateTime? ExchangeStart { get; set; }    // What Exchange says
        public DateTime? ExchangeEnd { get; set; }      // What Exchange says
        public string? ExchangeLocation { get; set; }   // What Exchange says
        public string? ExchangeSubject { get; set; }    // What Exchange says

        // Computed properties (not stored in DB)
        [System.Text.Json.Serialization.JsonIgnore]
        public List<string> Attendees
        {
            get
            {
                try
                {
                    return System.Text.Json.JsonSerializer.Deserialize<List<string>>(AttendeesJson) ?? new List<string>();
                }
                catch
                {
                    return new List<string>();
                }
            }
            set
            {
                AttendeesJson = System.Text.Json.JsonSerializer.Serialize(value);
            }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public int DurationMinutes => (int)(End - Start).TotalMinutes;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasChangedInOutlook
        {
            get
            {
                return ExchangeStart.HasValue &&
                       (ExchangeStart != Start ||
                        ExchangeEnd != End ||
                        ExchangeLocation != Location ||
                        ExchangeSubject != Subject);
            }
        }
    }

    public class CompletedMeeting
    {
        [Key]
        public int Id { get; set; }

        public int ManagerId { get; set; }
        public int SubordinateId { get; set; }

        public DateTime MeetingDate { get; set; }

        public int DurationMinutes { get; set; } = 20;

        public string Subject { get; set; } = "";

        public string Notes { get; set; } = "";

        public string? Location { get; set; } = "";

        // Optional: Link to Exchange meeting if it was created through calendar
        public string? ExchangeMeetingId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public string CreatedBy { get; set; } = "";
    }

    public class MeetingRecording
    {
        [Key]
        public int Id { get; set; }
        public int CompletedMeetingId { get; set; }  // Links to your existing CompletedMeeting
        public string AudioBlobUrl { get; set; } = "";
        public ProcessingStatus Status { get; set; } = ProcessingStatus.Processing;
        public string? ErrorMessage { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public enum ProcessingStatus
    {
        Processing = 1,
        Completed = 2,
        Failed = 3
    }

}