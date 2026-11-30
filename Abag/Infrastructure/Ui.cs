using Abag.Models;

namespace Abag.Infrastructure;

/// <summary>Labels, icons and CSS classes so status and priority are always shown with text + icon, never colour alone.</summary>
public static class Ui
{
    public static string Label(this TicketStatus s) => s switch
    {
        TicketStatus.InProgress => "In Progress",
        TicketStatus.WaitingOnUser => "Waiting on User",
        _ => s.ToString()
    };

    public static string Icon(this TicketStatus s) => s switch
    {
        TicketStatus.Open => "circle-dot",
        TicketStatus.InProgress => "play",
        TicketStatus.WaitingOnUser => "hourglass",
        TicketStatus.Resolved => "check-circle",
        TicketStatus.Closed => "lock",
        _ => "dot"
    };

    public static string Css(this TicketStatus s) => "st-" + s.ToString().ToLowerInvariant();

    /// <summary>Plain-language explanation for employees.</summary>
    public static string Plain(this TicketStatus s) => s switch
    {
        TicketStatus.Open => "Received. Waiting for a technician to pick it up.",
        TicketStatus.InProgress => "A technician is working on it.",
        TicketStatus.WaitingOnUser => "IT needs more information from you. Please reply.",
        TicketStatus.Resolved => "IT says this is fixed. Please confirm or reopen.",
        TicketStatus.Closed => "Closed. No further changes.",
        _ => ""
    };

    /// <summary>Plain-language status for employees, aware of whether a technician is already assigned.</summary>
    public static string Plain(this Ticket t) =>
        t.Status == TicketStatus.Open && t.AssignedTechnicianId is not null
            ? "A technician has been assigned and will start on it soon."
            : t.Status.Plain();

    public static string Label(this TicketPriority p) => p.ToString();

    public static string Icon(this TicketPriority p) => p switch
    {
        TicketPriority.Low => "arrow-down",
        TicketPriority.Medium => "equals",
        TicketPriority.High => "arrow-up",
        TicketPriority.Critical => "flame",
        _ => "dot"
    };

    public static string Css(this TicketPriority p) => "pr-" + p.ToString().ToLowerInvariant();

    public static string TicketNo(int id) => $"#{id:D4}";

    public static string Local(DateTime utc) => utc.ToLocalTime().ToString("MMM d, yyyy h:mm tt");

    public static string LocalDate(DateTime utc) => utc.ToLocalTime().ToString("MMM d, yyyy");

    public static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("o");

    public static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} hr ago";
        if (span.TotalDays < 2) return "yesterday";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} days ago";
        return LocalDate(utc);
    }

    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = span.Negate();
        if (span.TotalMinutes < 60) return $"{Math.Max(1, (int)span.TotalMinutes)} min";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} h {span.Minutes} min";
        return $"{(int)span.TotalDays} d {span.Hours} h";
    }

    public static string Hours(double? hours) => hours is null ? "—" : Duration(TimeSpan.FromHours(hours.Value));

    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1
            ? parts[0][..1].ToUpperInvariant()
            : (parts[0][..1] + parts[^1][..1]).ToUpperInvariant();
    }

    public static string FirstName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "there" : name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    public static string Greeting()
    {
        var h = DateTime.Now.Hour;
        return h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening";
    }

    /// <summary>Human sentence for an activity record.</summary>
    public static string Describe(string action, string? oldValue, string? newValue) => action switch
    {
        ActivityTypes.Created => "submitted the ticket",
        ActivityTypes.StatusChanged => $"changed status from {StatusText(oldValue)} to {StatusText(newValue)}",
        ActivityTypes.Claimed => "picked up the ticket",
        ActivityTypes.Assigned => $"assigned the ticket to {newValue}",
        ActivityTypes.Reassigned => $"reassigned the ticket from {oldValue} to {newValue}",
        ActivityTypes.Unassigned => $"returned the ticket to the queue (was {oldValue})",
        ActivityTypes.PriorityChanged => $"changed priority from {oldValue} to {newValue}",
        ActivityTypes.Reopened => "reopened the ticket",
        ActivityTypes.Replied => "replied",
        ActivityTypes.InternalNote => "added an internal note",
        ActivityTypes.Resolved => "recorded the resolution",
        _ => action
    };

    public static string ActivityIcon(string action) => action switch
    {
        ActivityTypes.Created => "plus",
        ActivityTypes.StatusChanged => "flow",
        ActivityTypes.Claimed or ActivityTypes.Assigned or ActivityTypes.Reassigned or ActivityTypes.Unassigned => "user",
        ActivityTypes.PriorityChanged => "flag",
        ActivityTypes.Reopened => "refresh",
        ActivityTypes.Replied => "message",
        ActivityTypes.InternalNote => "note",
        ActivityTypes.Resolved => "check-circle",
        _ => "dot"
    };

    private static string StatusText(string? value) =>
        Enum.TryParse<TicketStatus>(value, out var s) ? s.Label() : value ?? "—";
}

public static class AvailabilityUi
{
    public static string Label(this Availability a) => a switch
    {
        Availability.OnLeave => "On leave",
        _ => a.ToString()
    };

    public static string Icon(this Availability a) => a switch
    {
        Availability.Available => "check-circle",
        Availability.Busy => "clock",
        _ => "power"
    };

    public static string Css(this Availability a) => a switch
    {
        Availability.Available => "st-resolved",
        Availability.Busy => "st-waitingonuser",
        _ => "st-closed"
    };
}
