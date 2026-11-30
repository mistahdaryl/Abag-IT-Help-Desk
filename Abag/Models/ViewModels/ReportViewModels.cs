namespace Abag.Models.ViewModels;

public record StatCard(string Label, int Value, string Icon, string? Hint = null, string? Url = null, string Tone = "neutral");

public record DayBar(DateTime Date, int Created, int Resolved);

public record NameCount(string Name, int Count);

public class WorkloadRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int Open { get; set; }
    public int Urgent { get; set; }
    public int ResolvedRecently { get; set; }
}

public class RecentItem
{
    public int TicketId { get; set; }
    public string TicketTitle { get; set; } = "";
    public string ActorName { get; set; } = "";
    public string Action { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime When { get; set; }
}

public class DashboardViewModel
{
    public string Role { get; set; } = Roles.Employee;
    public string FirstName { get; set; } = "";
    public List<StatCard> Cards { get; set; } = new();
    public List<DayBar> Daily { get; set; } = new();
    public Dictionary<TicketPriority, int> PriorityMix { get; set; } = new();
    public Dictionary<TicketStatus, int> StatusMix { get; set; } = new();
    public int Total { get; set; }
    public int Done { get; set; }
    public List<RecentItem> Recent { get; set; } = new();
    public List<WorkloadRow> Workload { get; set; } = new();
    public int DonePercent => Total == 0 ? 0 : (int)Math.Round(Done * 100.0 / Total);
    /// <summary>Open, In Progress and Waiting on User together: everything not yet resolved.</summary>
    public int OpenCount => StatusMix.Where(kv => kv.Key != TicketStatus.Resolved && kv.Key != TicketStatus.Closed).Sum(kv => kv.Value);
}

public class AnalyticsViewModel
{
    public int Days { get; set; } = 30;
    public int Created { get; set; }
    public int Resolved { get; set; }
    public int OpenNow { get; set; }
    public double? AvgResolutionHours { get; set; }
    public int? ResponseMetPercent { get; set; }
    public List<DayBar> Daily { get; set; } = new();
    public Dictionary<TicketPriority, int> PriorityMix { get; set; } = new();
    public List<NameCount> Categories { get; set; } = new();
    public List<(TicketPriority Priority, double? AvgHours, int Count)> ResolutionByPriority { get; set; } = new();
    public List<WorkloadRow> Workload { get; set; } = new();
}

public class AboutViewModel
{
    public ContactMessage Form { get; set; } = new();
    public int TicketCount { get; set; }
    public int ResolvedCount { get; set; }
    public int TechnicianCount { get; set; }
    public int CategoryCount { get; set; }
}
