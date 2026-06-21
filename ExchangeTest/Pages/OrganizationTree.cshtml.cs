using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ExchangeTest.Models;
using ExchangeTest.Services;
using ExchangeTest.Extensions;
using ExchangeTest.Data;

namespace ExchangeTest.Pages
{
    public class OrganizationTreeModel : PageModel
    {
        private readonly AppDbContext _context;
        private readonly ProfileService _profileService;
        private readonly ILogger<OrganizationTreeModel> _logger;

        public OrganizationTreeModel(AppDbContext context, ProfileService profileService, ILogger<OrganizationTreeModel> logger)
        {
            _context = context;
            _profileService = profileService;
            _logger = logger;
        }

        public class OrgTreeNode
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            public string Email { get; set; } = "";
            public int Level { get; set; }

            // For possible future use
            public string Position { get; set; } = ""; // NEW: Job title/position
            public string Department { get; set; } = ""; // NEW: Department
            public string Color { get; set; } = "#3498db"; // NEW: Color coding

            // Meeting data with immediate superior
            public int? ManagerId { get; set; }
            public string? ManagerName { get; set; }
            public DateTime? LastMeetingDate { get; set; }
            public DateTime? NextScheduledMeetingDate { get; set; }
            public int MeetingIntervalDays { get; set; }
            public List<bool> MeetingComplianceHistory { get; set; } = new List<bool>();

            // Improved layout properties
            public List<OrgTreeNode> Children { get; set; } = new List<OrgTreeNode>();
            public string LayoutType { get; set; } = "balanced"; // balanced, left, right
            public int SubordinateCount { get; set; } = 0;
            public int TotalDescendants { get; set; } = 0;

            // Computed properties
            public int? DaysSinceLastMeeting => LastMeetingDate.HasValue
                ? (int)(DateTime.Today - LastMeetingDate.Value).TotalDays
                : null;

            public bool IsMeetingOverdue()
            {
                if (!LastMeetingDate.HasValue)
                    return true;

                return (DateTime.Today - LastMeetingDate.Value).TotalDays > MeetingIntervalDays;
            }

            public string GetMeetingStatus()
            {
                if (!LastMeetingDate.HasValue)
                    return "Ingen möteshistorik";

                var daysSince = DaysSinceLastMeeting ?? 0;

                if (daysSince > MeetingIntervalDays)
                    return $"{daysSince} dag{(daysSince == 1 ? "" : "ar")} sent";
                else if (daysSince == 0)
                    return "Met today";
                else
                    return $"Senast {daysSince} dag{(daysSince == 1 ? "" : "ar")} sedan";
            }

            public string GetStatusClass()
            {
                if (IsMeetingOverdue())
                    return "status-overdue";

                var daysSince = DaysSinceLastMeeting ?? 0;
                var daysUntilDue = MeetingIntervalDays - daysSince;

                if (daysUntilDue <= 3)
                    return "status-due-soon";
                else
                    return "status-good";
            }

            // NEW: Determine layout type based on children count
            public string GetLayoutClass()
            {
                return Children.Count switch
                {
                    0 => "leaf-node",
                    1 => "single-child",
                    2 => "two-children",
                    3 => "three-children",
                    >= 4 => "many-children",
                    _ => "balanced"
                };
            }

            // NEW: Get department color
            public string GetDepartmentColor()
            {
                return "#2c3e50";
            }
        }

        public OrgTreeNode? OrganizationRoot { get; set; }
        public string? CurrentUsername { get; set; }
        public Profile? CurrentProfile { get; set; }
        public string? ErrorMessage { get; set; }
        public int TotalPeople { get; set; }
        public int OverdueMeetings { get; set; }
        public int DueSoonMeetings { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            // Check if authenticated
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/OrganizationTree" });
            }

            CurrentUsername = EnterpriseSecureExchangeHelper.GetCurrentUsername(HttpContext.Session);

            try
            {
                CurrentProfile = await HttpContext.Session.GetCurrentProfileAsync(_profileService);
                if (CurrentProfile == null)
                {
                    ErrorMessage = "Could not load your profile. Please log in again.";
                    return Page();
                }

                await LoadOrganizationTreeAsync();
                CalculateStatistics();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading organization tree for user {Username}", CurrentUsername);
                ErrorMessage = $"Error loading organization tree: {ex.Message}";
            }

            return Page();
        }

        private async Task LoadOrganizationTreeAsync()
        {
            if (CurrentProfile == null) return;

            // Start with current user as root with enhanced data
            OrganizationRoot = new OrgTreeNode
            {
                Id = CurrentProfile.Id,
                Name = GetDisplayNameFromProfile(CurrentProfile),
                Email = CurrentProfile.Email,
                Level = 0,
                Position = "Director", // You could store this in Profile table
                Department = "Management",
                Color = "#2c3e50",
                MeetingIntervalDays = 0
            };

            // Load the tree recursively with improved layout
            await LoadChildrenRecursiveAsync(OrganizationRoot);

            // Calculate layout metrics after loading
            CalculateLayoutMetrics(OrganizationRoot);
        }

        private async Task LoadChildrenRecursiveAsync(OrgTreeNode parentNode)
        {
            // Get direct subordinates of this manager
            var subordinateRelationships = await _context.ManagerSubordinates
                .Where(ms => ms.ManagerId == parentNode.Id && ms.IsActive)
                .OrderBy(ms => ms.CreatedAt) // Consistent ordering
                .ToListAsync();

            if (!subordinateRelationships.Any())
                return;

            // Get all subordinate profile IDs
            var subordinateIds = subordinateRelationships.Select(ms => ms.SubordinateId).ToList();

            // Load all subordinate profiles in one query
            var subordinateProfiles = await _context.Profiles
                .Where(p => subordinateIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p);

            foreach (var relationship in subordinateRelationships)
            {
                if (!subordinateProfiles.TryGetValue(relationship.SubordinateId, out var subordinateProfile))
                    continue;

                var childNode = new OrgTreeNode
                {
                    Id = subordinateProfile.Id,
                    Name = GetDisplayNameFromProfile(subordinateProfile),
                    Level = parentNode.Level + 1,

                    // for posible future use

                    //Position = GetPosition(subordinateProfile),
                    //Department = GetDepartment(subordinateProfile),

                    ManagerId = parentNode.Id,
                    MeetingIntervalDays = relationship.MeetingIntervalDays
                };

                // Get meeting data for this subordinate with their manager
                await LoadMeetingDataAsync(childNode, parentNode.Id);

                // Add to parent's children
                parentNode.Children.Add(childNode);

                // Recursively load this person's subordinates
                await LoadChildrenRecursiveAsync(childNode);
            }

            // Improved sorting for better layout
            parentNode.Children = SortChildrenForOptimalLayout(parentNode.Children);
            parentNode.SubordinateCount = parentNode.Children.Count;
        }

        private List<OrgTreeNode> SortChildrenForOptimalLayout(List<OrgTreeNode> children)
        {
            // Sort by: 1) Number of descendants (heaviest branches first), 2) Name
            return children
                .OrderByDescending(c => c.TotalDescendants)
                .ThenBy(c => c.Name)
                .ToList();
        }

        private void CalculateLayoutMetrics(OrgTreeNode node)
        {
            // Calculate total descendants for each node (bottom-up)
            foreach (var child in node.Children)
            {
                CalculateLayoutMetrics(child);
            }

            node.TotalDescendants = node.Children.Sum(c => c.TotalDescendants + 1);

            // Determine optimal layout type based on children structure
            node.LayoutType = node.Children.Count switch
            {
                0 => "leaf",
                1 => "single",
                2 => "balanced",
                3 => "balanced",
                >= 4 => "compact",
                _ => "balanced"
            };
        }

        private async Task LoadMeetingDataAsync(OrgTreeNode subordinateNode, int managerId)
        {
            // Get last completed meeting
            var lastMeeting = await _context.CompletedMeetings
                .Where(m => m.ManagerId == managerId && m.SubordinateId == subordinateNode.Id)
                .OrderByDescending(m => m.MeetingDate)
                .FirstOrDefaultAsync();

            subordinateNode.LastMeetingDate = lastMeeting?.MeetingDate;

            // Get next scheduled meeting
            var nextMeeting = await _context.Meetings
                .Where(m => m.ManagerId == managerId &&
                           m.SubordinateId == subordinateNode.Id &&
                           m.Start >= DateTime.Today)
                .OrderBy(m => m.Start)
                .FirstOrDefaultAsync();

            subordinateNode.NextScheduledMeetingDate = nextMeeting?.Start;

            // Calculate meeting compliance history (last 5 periods)
            subordinateNode.MeetingComplianceHistory = await CalculateMeetingComplianceAsync(
                managerId, subordinateNode.Id, subordinateNode.MeetingIntervalDays);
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

        private void CalculateStatistics()
        {
            if (OrganizationRoot == null) return;

            var allNodes = new List<OrgTreeNode>();
            CollectAllNodes(OrganizationRoot, allNodes);

            // Exclude root (current user) from statistics since they don't report to anyone
            var reportingNodes = allNodes.Where(n => n.Level > 0).ToList();

            TotalPeople = reportingNodes.Count;
            OverdueMeetings = reportingNodes.Count(n => n.IsMeetingOverdue());

            // Due soon = within 3 days of interval but not overdue
            DueSoonMeetings = reportingNodes.Count(n =>
            {
                if (n.IsMeetingOverdue() || !n.LastMeetingDate.HasValue)
                    return false;

                var daysSince = n.DaysSinceLastMeeting ?? 0;
                var daysUntilDue = n.MeetingIntervalDays - daysSince;
                return daysUntilDue <= 3 && daysUntilDue > 0;
            });
        }

        private void CollectAllNodes(OrgTreeNode node, List<OrgTreeNode> allNodes)
        {
            allNodes.Add(node);
            foreach (var child in node.Children)
            {
                CollectAllNodes(child, allNodes);
            }
        }

        // Helper methods for enhanced data
        private static string GetDisplayNameFromProfile(Profile profile)
        {
            if (!string.IsNullOrEmpty(profile.FirstName) || !string.IsNullOrEmpty(profile.LastName))
            {
                return $"{profile.FirstName} {profile.LastName}".Trim();
            }
            return profile.Email.Split('@')[0];
        }

        private string GetPosition(Profile subordinate)
        {
            return "Manager";
        }

        private string GetDepartment(Profile subordinate)
        {
            return "General";
        }
    }
}