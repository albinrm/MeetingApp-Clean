using ExchangeTest.Models;
using ExchangeTest.Data;
using Microsoft.Exchange.WebServices.Data;
using Microsoft.EntityFrameworkCore;
using System.Threading.Tasks;  // Explicitly import System.Threading.Tasks

namespace ExchangeTest.Services
{
    public class MeetingService
    {
        private readonly AppDbContext _context;
        private readonly ILogger<MeetingService> _logger; 

        public MeetingService(AppDbContext context, ILogger<MeetingService> logger) // Add logger parameter
        {
            _context = context;
            _logger = logger; // Add this line
        }

        public async System.Threading.Tasks.Task<List<Meeting>> GetAllMeetingsAsync()
        {
            return await _context.Meetings
                .OrderBy(m => m.Start)
                .ToListAsync();
        }

        public async System.Threading.Tasks.Task<Meeting?> GetMeetingAsync(int id)
        {
            return await _context.Meetings.FindAsync(id);
        }

        public async System.Threading.Tasks.Task<Meeting?> GetMeetingByExchangeIdAsync(string exchangeId)
        {
            return await _context.Meetings
                .FirstOrDefaultAsync(m => m.ExchangeId == exchangeId);
        }

        public async System.Threading.Tasks.Task<Meeting> AddMeetingAsync(Meeting meeting)
        {
            meeting.CreatedAt = DateTime.Now;
            meeting.LastSyncedAt = DateTime.Now;

            _context.Meetings.Add(meeting);
            await _context.SaveChangesAsync();

            return meeting;
        }

        public async System.Threading.Tasks.Task<bool> UpdateMeetingAsync(int id, Meeting updatedMeeting)
        {
            var existing = await GetMeetingAsync(id);
            if (existing == null) return false;

            existing.Subject = updatedMeeting.Subject;
            existing.Start = updatedMeeting.Start;
            existing.End = updatedMeeting.End;
            existing.Location = updatedMeeting.Location;
            existing.Body = updatedMeeting.Body;
            existing.Attendees = updatedMeeting.Attendees;

            await _context.SaveChangesAsync();
            return true;
        }

        public async System.Threading.Tasks.Task<bool> DeleteMeetingAsync(int id)
        {
            var meeting = await GetMeetingAsync(id);
            if (meeting == null) return false;

            _context.Meetings.Remove(meeting);
            await _context.SaveChangesAsync();
            return true;
        }

        //TODO limit to only users meetings with a sync date < due date
        public async System.Threading.Tasks.Task<List<Meeting>> SyncWithExchangeAsync(ExchangeService service)
        {
            var syncResults = new List<Meeting>();

            try
            {
                // Get all our tracked meetings that have Exchange IDs
                var trackedMeetings = await _context.Meetings
                    .Where(m => !string.IsNullOrEmpty(m.ExchangeId))
                    .ToListAsync();

                foreach (var meeting in trackedMeetings)
                {
                    try
                    {
                        // Try to get the appointment from Exchange
                        var appointment = Appointment.Bind(service, new ItemId(meeting.ExchangeId));

                        // Update Exchange data
                        meeting.ExchangeStart = appointment.Start;
                        meeting.ExchangeEnd = appointment.End;
                        meeting.ExchangeLocation = appointment.Location;
                        meeting.ExchangeSubject = appointment.Subject;
                        meeting.LastSyncedAt = DateTime.Now;

                        // Check if it's out of sync
                        meeting.IsOutOfSync = meeting.HasChangedInOutlook;

                        syncResults.Add(meeting);
                    }
                    catch (ServiceResponseException ex) when (ex.ErrorCode == ServiceError.ErrorItemNotFound)
                    {
                        // Meeting was deleted in Outlook
                        meeting.IsOutOfSync = true;
                        meeting.ExchangeStart = null;
                        meeting.ExchangeEnd = null;
                        meeting.ExchangeLocation = "DELETED";
                        meeting.ExchangeSubject = "DELETED";
                        meeting.LastSyncedAt = DateTime.Now;
                        syncResults.Add(meeting);
                    }
                    catch (Exception ex)
                    {
                        // Other sync error
                        Console.WriteLine($"Error syncing meeting {meeting.Id}: {ex.Message}");
                    }
                }

                // Save all changes to database
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during Exchange sync: {ex.Message}");
            }

            return syncResults;
        }

        public async System.Threading.Tasks.Task AcceptExchangeChangesAsync(int meetingId)
        {
            var meeting = await GetMeetingAsync(meetingId);
            if (meeting == null || !meeting.HasChangedInOutlook) return;

            // Update our local data with Exchange data
            if (meeting.ExchangeStart.HasValue) meeting.Start = meeting.ExchangeStart.Value;
            if (meeting.ExchangeEnd.HasValue) meeting.End = meeting.ExchangeEnd.Value;
            if (!string.IsNullOrEmpty(meeting.ExchangeLocation)) meeting.Location = meeting.ExchangeLocation;
            if (!string.IsNullOrEmpty(meeting.ExchangeSubject)) meeting.Subject = meeting.ExchangeSubject;

            meeting.IsOutOfSync = false;
            meeting.LastSyncedAt = DateTime.Now;

            await _context.SaveChangesAsync();
        }

        public async System.Threading.Tasks.Task<List<Meeting>> GetUpcomingMeetingsAsync(int days = 7)
        {
            var cutoff = DateTime.Now.AddDays(days);
            return await _context.Meetings
                .Where(m => m.Start >= DateTime.Now && m.Start <= cutoff)
                .OrderBy(m => m.Start)
                .ToListAsync();
        }

        public async System.Threading.Tasks.Task<List<Meeting>> GetOutOfSyncMeetingsAsync()
        {
            return await _context.Meetings
                .Where(m => m.IsOutOfSync)
                .OrderBy(m => m.Start)
                .ToListAsync();
        }

        public async System.Threading.Tasks.Task<List<Meeting>> GetMeetingsByUserAsync(string username)
        {
            return await _context.Meetings
                .Where(m => m.CreatedBy == username)
                .OrderBy(m => m.Start)
                .ToListAsync();
        }
        // Add these methods to your existing MeetingService class

        public async Task<(List<CompletedMeeting> completed, List<Meeting> scheduled)> GetMeetingsForSubordinateAsync(int subordinateId)
        {
            try
            {
                // Get completed meetings (past)
                var completedMeetings = await _context.CompletedMeetings
                    .Where(m => m.SubordinateId == subordinateId)
                    .OrderByDescending(m => m.MeetingDate)
                    .ToListAsync();

                // Get scheduled meetings (future/not completed)
                var plannedMeetings = await _context.Meetings
                    .Where(m => m.SubordinateId == subordinateId &&
                               m.ManagerId != null &&  // Only one-on-one meetings
                               m.Start >= DateTime.Today)  // Future meetings only
                    .OrderBy(m => m.Start)
                    .ToListAsync();

                return (completedMeetings, plannedMeetings);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get meetings for subordinate: {SubordinateId}", subordinateId);
                throw new InvalidOperationException($"Failed to retrieve meetings for subordinate {subordinateId}", ex);
            }
        }

        public async Task<object?> GetMeetingDetailsAsync(string meetingId)
        {
            try
            {
                // Parse the meeting ID to determine type and actual ID
                var parts = meetingId.Split('_');
                if (parts.Length != 2)
                {
                    return null;
                }

                var type = parts[0]; // "completed" or "scheduled"
                var id = int.Parse(parts[1]);

                if (type == "completed")
                {
                    return await _context.CompletedMeetings
                        .FirstOrDefaultAsync(m => m.Id == id);
                }
                else if (type == "scheduled")
                {
                    return await _context.Meetings
                        .FirstOrDefaultAsync(m => m.Id == id);
                }

                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get meeting details for ID: {MeetingId}", meetingId);
                return null;
            }
        }
    }
}