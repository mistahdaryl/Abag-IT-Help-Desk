using Abag.Models;
using Abag.Services;

namespace Abag.Tests;

/// <summary>Business rules BR-5, BR-6 and BR-10 (pure functions, no database).</summary>
public class TicketRulesTests
{
    [Theory]
    [InlineData(TicketStatus.Open, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.WaitingOnUser)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Resolved)]
    [InlineData(TicketStatus.WaitingOnUser, TicketStatus.InProgress)]
    [InlineData(TicketStatus.WaitingOnUser, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Closed)]
    [InlineData(TicketStatus.Resolved, TicketStatus.InProgress)]
    public void Technician_can_make_flow_moves(TicketStatus from, TicketStatus to) =>
        Assert.True(TicketRules.CanStaffMove(from, to, isAdmin: false));

    [Theory]
    [InlineData(TicketStatus.Open, TicketStatus.Resolved)]        // must start work first
    [InlineData(TicketStatus.Open, TicketStatus.WaitingOnUser)]
    [InlineData(TicketStatus.Open, TicketStatus.Closed)]          // only admins close from Open
    [InlineData(TicketStatus.Closed, TicketStatus.Open)]          // only admins reopen Closed
    [InlineData(TicketStatus.InProgress, TicketStatus.Open)]
    [InlineData(TicketStatus.InProgress, TicketStatus.InProgress)]
    public void Technician_cannot_make_other_moves(TicketStatus from, TicketStatus to) =>
        Assert.False(TicketRules.CanStaffMove(from, to, isAdmin: false));

    [Fact]
    public void Admin_can_close_any_open_ticket_and_reopen_a_closed_one()
    {
        Assert.True(TicketRules.CanStaffMove(TicketStatus.Open, TicketStatus.Closed, isAdmin: true));
        Assert.True(TicketRules.CanStaffMove(TicketStatus.WaitingOnUser, TicketStatus.Closed, isAdmin: true));
        Assert.True(TicketRules.CanStaffMove(TicketStatus.Closed, TicketStatus.Open, isAdmin: true));
        Assert.False(TicketRules.CanStaffMove(TicketStatus.Closed, TicketStatus.Resolved, isAdmin: true));
    }

    [Fact]
    public void Response_targets_follow_BR10()
    {
        var monday9am = new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc);
        Assert.Equal(monday9am.AddHours(1), TicketRules.ResponseDue(monday9am, TicketPriority.Critical));
        Assert.Equal(monday9am.AddHours(4), TicketRules.ResponseDue(monday9am, TicketPriority.High));
        Assert.Equal(monday9am.AddDays(1), TicketRules.ResponseDue(monday9am, TicketPriority.Medium));
        Assert.Equal(monday9am.AddDays(3), TicketRules.ResponseDue(monday9am, TicketPriority.Low));
    }

    [Fact]
    public void Business_days_skip_the_weekend()
    {
        var friday = new DateTime(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(DayOfWeek.Monday, TicketRules.AddBusinessDays(friday, 1).DayOfWeek);
        Assert.Equal(new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), TicketRules.AddBusinessDays(friday, 3));
    }

    [Fact]
    public void Overdue_only_when_no_response_and_target_passed()
    {
        var created = DateTime.UtcNow.AddHours(-2);
        var t = new Ticket { CreatedAt = created, Priority = TicketPriority.Critical, Status = TicketStatus.Open };
        Assert.True(TicketRules.IsResponseOverdue(t, DateTime.UtcNow));

        t.FirstResponseAt = created.AddMinutes(30);
        Assert.False(TicketRules.IsResponseOverdue(t, DateTime.UtcNow));
        Assert.True(TicketRules.ResponseMet(t));

        var resolved = new Ticket { CreatedAt = created, Priority = TicketPriority.Critical, Status = TicketStatus.Resolved };
        Assert.False(TicketRules.IsResponseOverdue(resolved, DateTime.UtcNow));
    }
}
