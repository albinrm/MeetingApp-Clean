using ExchangeTest.Models;
using ExchangeTest.Data;
using Microsoft.EntityFrameworkCore;

namespace ExchangeTest.Services
{
    public class SubordinateService
    {
        private readonly AppDbContext _context;
        private readonly ILogger<SubordinateService> _logger;

        public SubordinateService(AppDbContext context, ILogger<SubordinateService> logger)
        {
            _context = context;
            _logger = logger;
        }

        // Manager-Subordinate relationship management
        public async Task<ManagerSubordinate> AddSubordinateAsync(int managerId, int subordinateId, int meetingIntervalDays = 30)
        {
            // Check if relationship already exists
            var existing = await _context.ManagerSubordinates
                .FirstOrDefaultAsync(ms => ms.ManagerId == managerId && ms.SubordinateId == subordinateId);

            if (existing != null)
            {
                if (!existing.IsActive)
                {
                    existing.IsActive = true;
                    existing.MeetingIntervalDays = meetingIntervalDays;
                    await _context.SaveChangesAsync();
                    return existing;
                }
                throw new InvalidOperationException("Subordinate relationship already exists");
            }

            // Prevent self-reference
            if (managerId == subordinateId)
            {
                throw new InvalidOperationException("A user cannot be their own subordinate");
            }

            var managerSubordinate = new ManagerSubordinate
            {
                ManagerId = managerId,
                SubordinateId = subordinateId,
                MeetingIntervalDays = meetingIntervalDays
            };

            _context.ManagerSubordinates.Add(managerSubordinate);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Added subordinate relationship: Manager {ManagerId} -> Subordinate {SubordinateId}",
                managerId, subordinateId);

            return managerSubordinate;
        }

        public async Task<bool> RemoveSubordinateAsync(int managerId, int subordinateId)
        {
            var relationship = await _context.ManagerSubordinates
                .FirstOrDefaultAsync(ms => ms.ManagerId == managerId && ms.SubordinateId == subordinateId);

            if (relationship == null) return false;

            relationship.IsActive = false;
            await _context.SaveChangesAsync();

            _logger.LogInformation("Removed subordinate relationship: Manager {ManagerId} -> Subordinate {SubordinateId}",
                managerId, subordinateId);

            return true;
        }

        public async Task<List<ManagerSubordinate>> GetSubordinatesAsync(int managerId)
        {
            return await _context.ManagerSubordinates
                .Where(ms => ms.ManagerId == managerId && ms.IsActive)
                .ToListAsync();
        }

        public async Task<bool> UpdateMeetingIntervalAsync(int managerId, int subordinateId, int newIntervalDays)
        {
            var relationship = await _context.ManagerSubordinates
                .FirstOrDefaultAsync(ms => ms.ManagerId == managerId && ms.SubordinateId == subordinateId);

            if (relationship == null) return false;

            relationship.MeetingIntervalDays = newIntervalDays;
            await _context.SaveChangesAsync();

            return true;
        }

        // Meeting scheduling and completion
        public async Task<Meeting> ScheduleMeetingAsync(int managerId, int subordinateId, DateTime scheduledDate,
            string subject = "", string location = "", int durationMinutes = 60)
        {
            var scheduledMeeting = new Meeting
            {
                ManagerId = managerId,
                SubordinateId = subordinateId,
                Start = scheduledDate,
                End = scheduledDate+TimeSpan.FromDays(durationMinutes),
                Subject = string.IsNullOrEmpty(subject) ? "One-on-One Meeting" : subject,
                Location = location,
                CreatedBy = "System" // You might want to pass the actual user
            };

            _context.Meetings.Add(scheduledMeeting);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Scheduled meeting: Manager {ManagerId} with Subordinate {SubordinateId} on {Date}",
                managerId, subordinateId, scheduledDate);

            return scheduledMeeting;
        }

        public async Task<CompletedMeeting> CompleteMeetingAsync(int managerId, int subordinateId, DateTime meetingDate,
            string notes = "", string subject = "", string location = "", int durationMinutes = 60)
        {
            var completedMeeting = new CompletedMeeting
            {
                ManagerId = managerId,
                SubordinateId = subordinateId,
                MeetingDate = meetingDate,
                Subject = string.IsNullOrEmpty(subject) ? "One-on-One Meeting" : subject,
                Notes = notes,
                Location = location,
                DurationMinutes = durationMinutes,
                CreatedBy = "System" // You might want to pass the actual user
            };

            _context.CompletedMeetings.Add(completedMeeting);


            await _context.SaveChangesAsync();

            _logger.LogInformation("Completed meeting: Manager {ManagerId} with Subordinate {SubordinateId} on {Date}",
                managerId, subordinateId, meetingDate);

            return completedMeeting;
        }

        public async Task<List<CompletedMeeting>> GetMeetingHistoryAsync(int managerId, int subordinateId, int? limitCount = null)
        {
            var query = _context.CompletedMeetings
                .Where(cm => cm.ManagerId == managerId && cm.SubordinateId == subordinateId)
                .OrderByDescending(cm => cm.MeetingDate);

            if (limitCount.HasValue)
            {
                query = (IOrderedQueryable<CompletedMeeting>)query.Take(limitCount.Value);
            }

            return await query.ToListAsync();
        }

        public async Task<DateTime?> GetLastMeetingDateAsync(int managerId, int subordinateId)
        {
            var lastMeeting = await _context.CompletedMeetings
                .Where(cm => cm.ManagerId == managerId && cm.SubordinateId == subordinateId)
                .OrderByDescending(cm => cm.MeetingDate)
                .FirstOrDefaultAsync();

            return lastMeeting?.MeetingDate;
        }

        public async Task<DateTime?> GetNextScheduledMeetingAsync(int managerId, int subordinateId)
        {
            var nextMeeting = await _context.Meetings
                .Where(sm => sm.ManagerId == managerId &&
                           sm.SubordinateId == subordinateId &&
                           sm.Start >= DateTime.Today)
                .OrderBy(sm => sm.Start)
                .FirstOrDefaultAsync();

            return nextMeeting?.Start;
        }

        public async Task<List<(ManagerSubordinate Relationship, Profile SubordinateProfile)>> GetOverdueMeetingsAsync(int managerId)
        {
            var subordinates = await GetSubordinatesAsync(managerId);
            var overdueRelationships = new List<(ManagerSubordinate, Profile)>();

            // Get all subordinate IDs
            var subordinateIds = subordinates.Select(s => s.SubordinateId).ToList();

            // Load profiles for all subordinates
            var profiles = await _context.Profiles
                .Where(p => subordinateIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p);

            foreach (var subordinate in subordinates)
            {
                var lastMeetingDate = await GetLastMeetingDateAsync(managerId, subordinate.SubordinateId);

                if (lastMeetingDate == null ||
                    (DateTime.Today - lastMeetingDate.Value).TotalDays > subordinate.MeetingIntervalDays)
                {
                    if (profiles.TryGetValue(subordinate.SubordinateId, out var profile))
                    {
                        overdueRelationships.Add((subordinate, profile));
                    }
                }
            }

            return overdueRelationships;
        }

        // Utility methods
        public async Task<bool> IsSubordinateOfAsync(int managerId, int potentialSubordinateId)
        {
            return await _context.ManagerSubordinates
                .AnyAsync(ms => ms.ManagerId == managerId &&
                              ms.SubordinateId == potentialSubordinateId &&
                              ms.IsActive);
        }

        // Returns true if potentialSubordinateId is a direct OR transitive subordinate of managerId
        public async Task<bool> IsTransitiveSubordinateOfAsync(int managerId, int potentialSubordinateId)
        {
            var allRelationships = await _context.ManagerSubordinates
                .Where(ms => ms.IsActive)
                .Select(ms => new { ms.ManagerId, ms.SubordinateId })
                .ToListAsync();

            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(managerId);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!visited.Add(current)) continue;

                foreach (var rel in allRelationships.Where(r => r.ManagerId == current))
                {
                    if (rel.SubordinateId == potentialSubordinateId) return true;
                    queue.Enqueue(rel.SubordinateId);
                }
            }

            return false;
        }

        public async Task<List<Profile>> GetAvailableSubordinatesAsync(int managerId, ProfileService profileService)
        {
            // Get all profiles except:
            // 1. The manager themselves
            // 2. People who are already their subordinates
            var existingSubordinateIds = await _context.ManagerSubordinates
                .Where(ms => ms.ManagerId == managerId && ms.IsActive)
                .Select(ms => ms.SubordinateId)
                .ToListAsync();

            var allProfiles = await profileService.GetAllProfilesAsync();

            return allProfiles
                .Where(p => p.Id != managerId && !existingSubordinateIds.Contains(p.Id))
                .ToList();
        }
    }
}