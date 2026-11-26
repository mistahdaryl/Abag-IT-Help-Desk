using Abag.Models;

namespace Abag.Services;

/// <summary>
/// Business rules BR-5, BR-6 and BR-10 (SRS section 5.5, Figure 3 Ticket Status Flow).
/// </summary>
public static class TicketRules
{
    public static readonly TicketStatus[] FlowOrder =
    {
        TicketStatus.Open, TicketStatus.InProgress, TicketStatus.WaitingOnUser, TicketStatus.Resolved, TicketStatus.Closed
    };

    /// <summary>Status changes a technician or administrator may make from the Flow Rail.</summary>
    public static bool CanStaffMove(TicketStatus from, TicketStatus to, bool isAdmin)
    {
        if (from == to) return false;

        // Administrators can close any ticket from the actions menu, and are the only ones who can reopen a Closed ticket.
        if (isAdmin && to == TicketStatus.Closed) return true;
        if (from == TicketStatus.Closed) return isAdmin && to == TicketStatus.Open;

        return (from, to) switch
        {
            (TicketStatus.Open, TicketStatus.InProgress) => true,            // technician starts work
            (TicketStatus.InProgress, TicketStatus.WaitingOnUser) => true,   // needs info from requester
            (TicketStatus.InProgress, TicketStatus.Resolved) => true,        // fix applied
            (TicketStatus.WaitingOnUser, TicketStatus.InProgress) => true,   // info received another way
            (TicketStatus.WaitingOnUser, TicketStatus.Resolved) => true,
            (TicketStatus.Resolved, TicketStatus.Closed) => true,            // technician closes
            (TicketStatus.Resolved, TicketStatus.InProgress) => true,        // fix didn't hold, back to work
            _ => false
        };
    }

    public static List<TicketStatus> StaffTargets(TicketStatus from, bool isAdmin) =>
        FlowOrder.Where(to => CanStaffMove(from, to, isAdmin)).ToList();

    /// <summary>BR-10 target first response time.</summary>
    public static DateTime ResponseDue(DateTime createdUtc, TicketPriority priority) => priority switch
    {
        TicketPriority.Critical => createdUtc.AddHours(1),
        TicketPriority.High => createdUtc.AddHours(4),
        TicketPriority.Medium => AddBusinessDays(createdUtc, 1),
        _ => AddBusinessDays(createdUtc, 3)
    };

    public static string TargetText(TicketPriority priority) => priority switch
    {
        TicketPriority.Critical => "1 hour",
        TicketPriority.High => "4 hours",
        TicketPriority.Medium => "1 business day",
        _ => "3 business days"
    };

    public static bool IsResponseOverdue(Ticket t, DateTime nowUtc) =>
        t.FirstResponseAt is null && t.IsActive && nowUtc > ResponseDue(t.CreatedAt, t.Priority);

    public static bool ResponseMet(Ticket t) =>
        t.FirstResponseAt is not null && t.FirstResponseAt <= ResponseDue(t.CreatedAt, t.Priority);

    public static DateTime AddBusinessDays(DateTime start, int days)
    {
        var d = start;
        while (days > 0)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday) days--;
        }
        return d;
    }
}
