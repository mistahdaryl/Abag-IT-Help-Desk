using Abag.Infrastructure;
using Abag.Models;
using Xunit;

namespace Abag.Tests;

/// <summary>Wording shown to employees (UI update, Nov 2026).</summary>
public class UiTextTests
{
    [Fact]
    public void Open_ticket_with_a_technician_does_not_say_waiting_for_pickup()
    {
        var t = new Ticket { Status = TicketStatus.Open, AssignedTechnicianId = "tech-1" };
        Assert.Equal("A technician has been assigned and will start on it soon.", t.Plain());
    }

    [Fact]
    public void Open_ticket_without_a_technician_says_waiting_for_pickup()
    {
        var t = new Ticket { Status = TicketStatus.Open };
        Assert.Contains("Waiting for a technician", t.Plain());
    }

    [Fact]
    public void Claim_activity_uses_plain_words()
    {
        Assert.Equal("picked up the ticket", Ui.Describe(ActivityTypes.Claimed, null, null));
    }
}
