using Abag.Models;
using Abag.Models.ViewModels;

namespace Abag.Tests;

public class MonitorTests
{
    [Theory]
    [InlineData(ActivityTypes.Created, null, TicketStatus.Open)]
    [InlineData(ActivityTypes.StatusChanged, "WaitingOnUser", TicketStatus.WaitingOnUser)]
    [InlineData(ActivityTypes.StatusChanged, "Closed", TicketStatus.Closed)]
    [InlineData(ActivityTypes.Reopened, "InProgress", TicketStatus.InProgress)]
    [InlineData(ActivityTypes.Reopened, "Open", TicketStatus.Open)]
    [InlineData(ActivityTypes.PriorityChanged, "Open", null)]
    [InlineData(ActivityTypes.StatusChanged, "99", null)]
    [InlineData(ActivityTypes.StatusChanged, null, null)]
    public void Only_recorded_stage_changes_mark_visits(string action, string? value, TicketStatus? expected)
    {
        var activity = new TicketActivity { Action = action, NewValue = value };
        Assert.Equal(expected, TimelineItem.StageFor(activity));
    }
}
