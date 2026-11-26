using Abag.Models;
using Abag.Services;
using Microsoft.EntityFrameworkCore;

namespace Abag.Tests;

/// <summary>TicketService against a real (in-memory) EF Core database: permissions, workflow and records.</summary>
public class TicketServiceTests
{
    [Fact]
    public async Task New_ticket_starts_Open_with_requester_and_history()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        Assert.Equal(TicketStatus.Open, t.Status);                         // BR-2
        Assert.Equal(app.Employee.Id, t.RequesterId);                       // TKT-4
        Assert.Null(t.AssignedTechnicianId);
        Assert.True(await app.Db.TicketActivities.AnyAsync(a => a.TicketId == t.Id && a.Action == ActivityTypes.Created));
    }

    [Fact]
    public async Task Employees_only_see_their_own_tickets()
    {
        using var app = await TestApp.CreateAsync();
        var mine = await app.SubmitAsync(app.Employee);
        await app.SubmitAsync(app.OtherEmployee);

        var visible = await app.Tickets.Visible(app.Employee).ToListAsync();   // TRK-1, BR-3
        Assert.Single(visible);
        Assert.Equal(mine.Id, visible[0].Id);
        Assert.Equal(2, await app.Tickets.Visible(app.Admin).CountAsync());
    }

    [Fact]
    public async Task Technician_does_not_see_tickets_assigned_to_someone_else()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ClaimAsync(t.Id, app.Tech2);

        Assert.Empty(await app.Tickets.Visible(app.Tech1).ToListAsync());
        Assert.Single(await app.Tickets.Visible(app.Tech2).ToListAsync());
    }

    [Fact]
    public async Task Employee_cannot_change_status()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        var r = await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, null, app.Employee);

        Assert.False(r.Ok);
        Assert.Equal(403, r.StatusCode);                                     // BR-4
        Assert.Equal(TicketStatus.Open, (await app.ReloadAsync(t.Id)).Status);
    }

    [Fact]
    public async Task Starting_work_on_an_unassigned_ticket_claims_it()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        var r = await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, null, app.Tech1);

        Assert.True(r.Ok, r.Message);
        var saved = await app.ReloadAsync(t.Id);
        Assert.Equal(TicketStatus.InProgress, saved.Status);
        Assert.Equal(app.Tech1.Id, saved.AssignedTechnicianId);
        Assert.NotNull(saved.FirstResponseAt);
    }

    [Fact]
    public async Task Skipping_steps_in_the_flow_is_refused()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        var r = await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.Resolved, null, app.Tech1, "Fixed it");

        Assert.False(r.Ok);
        Assert.Equal(400, r.StatusCode);
    }

    [Fact]
    public async Task Resolving_requires_a_resolution_and_records_it()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, null, app.Tech1);

        var missing = await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.Resolved, null, app.Tech1, "   ");
        Assert.False(missing.Ok);

        var ok = await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.Resolved, null, app.Tech1, "Replaced the power adapter.");
        Assert.True(ok.Ok, ok.Message);

        var saved = await app.ReloadAsync(t.Id);
        Assert.Equal(TicketStatus.Resolved, saved.Status);
        Assert.Equal("Replaced the power adapter.", saved.ResolutionSummary);
        Assert.NotNull(saved.ResolvedAt);                                     // ASG-6
        Assert.True(await app.Db.TicketComments.AnyAsync(c => c.TicketId == t.Id && c.Body.Contains("Replaced the power adapter")));
    }

    [Fact]
    public async Task Undefined_status_or_priority_values_are_rejected()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        Assert.False((await app.Tickets.ChangeStatusAsync(t.Id, (TicketStatus)99, null, app.Admin)).Ok);
        Assert.False((await app.Tickets.ChangePriorityAsync(t.Id, (TicketPriority)99, null, app.Admin)).Ok);
        Assert.Equal(TicketPriority.Medium, (await app.ReloadAsync(t.Id)).Priority);
    }

    [Fact]
    public async Task Requester_reply_while_waiting_returns_ticket_to_in_progress()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, null, app.Tech1);
        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.WaitingOnUser, null, app.Tech1);

        var r = await app.Tickets.ReplyAsync(t.Id, "It is a Dell Latitude.", isInternal: false, app.Employee);

        Assert.True(r.Ok, r.Message);
        Assert.Equal(TicketStatus.InProgress, (await app.ReloadAsync(t.Id)).Status);   // BR-5
    }

    [Fact]
    public async Task Employees_cannot_write_internal_notes()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        var r = await app.Tickets.ReplyAsync(t.Id, "secret", isInternal: true, app.Employee);

        Assert.False(r.Ok);
        Assert.False(await app.Db.TicketComments.AnyAsync(c => c.TicketId == t.Id));      // BR-7
    }

    [Fact]
    public async Task Unassigned_technician_cannot_reply_publicly_until_they_claim()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        Assert.False((await app.Tickets.ReplyAsync(t.Id, "Hello", false, app.Tech1)).Ok);   // TRK-4
        await app.Tickets.ClaimAsync(t.Id, app.Tech1);
        Assert.True((await app.Tickets.ReplyAsync(t.Id, "Hello", false, app.Tech1)).Ok);
    }

    [Fact]
    public async Task Only_the_requester_can_reopen_and_only_when_resolved()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        Assert.False((await app.Tickets.ReopenAsync(t.Id, app.Employee)).Ok);            // still Open

        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, null, app.Tech1);
        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.Resolved, null, app.Tech1, "Done");

        Assert.False((await app.Tickets.ReopenAsync(t.Id, app.OtherEmployee)).Ok);
        Assert.True((await app.Tickets.ReopenAsync(t.Id, app.Employee)).Ok);              // BR-6
        var saved = await app.ReloadAsync(t.Id);
        Assert.Equal(TicketStatus.Open, saved.Status);
        Assert.Null(saved.ResolvedAt);
    }

    [Fact]
    public async Task Closed_tickets_are_read_only()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.Closed, null, app.Admin);

        Assert.False((await app.Tickets.ReplyAsync(t.Id, "Anything?", false, app.Employee)).Ok);
        Assert.False((await app.Tickets.ClaimAsync(t.Id, app.Tech1)).Ok);
        Assert.False((await app.Tickets.ChangePriorityAsync(t.Id, TicketPriority.High, null, app.Admin)).Ok);
    }

    [Fact]
    public async Task A_claimed_ticket_cannot_be_claimed_again()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ClaimAsync(t.Id, app.Tech1);

        var r = await app.Tickets.ClaimAsync(t.Id, app.Tech2);

        Assert.False(r.Ok);
        Assert.Equal(409, r.StatusCode);
        Assert.Equal(app.Tech1.Id, (await app.ReloadAsync(t.Id)).AssignedTechnicianId);
    }

    [Fact]
    public async Task Only_admins_assign_and_only_to_technicians()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);

        Assert.Equal(403, (await app.Tickets.AssignAsync(t.Id, app.Tech2.Id, app.Tech1)).StatusCode);   // ASG-3
        Assert.False((await app.Tickets.AssignAsync(t.Id, app.Employee.Id, app.Admin)).Ok);

        var r = await app.Tickets.AssignAsync(t.Id, app.Tech2.Id, app.Admin);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(app.Tech2.Id, (await app.ReloadAsync(t.Id)).AssignedTechnicianId);
        Assert.True(await app.Db.Notifications.AnyAsync(n => n.UserId == app.Tech2.Id && n.TicketId == t.Id));   // NTF-4
    }

    [Fact]
    public async Task Stale_version_is_reported_as_a_conflict()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        var versionSeenByTech1 = (await app.ReloadAsync(t.Id)).Version;

        // Someone else changes the ticket first.
        await app.Tickets.ChangePriorityAsync(t.Id, TicketPriority.High, null, app.Admin);

        var r = await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, versionSeenByTech1, app.Tech1);
        Assert.False(r.Ok);
        Assert.Equal(409, r.StatusCode);                                      // SRS 5.2 concurrent edits
    }

    [Fact]
    public async Task Requester_is_notified_of_status_changes_and_replies()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ChangeStatusAsync(t.Id, TicketStatus.InProgress, null, app.Tech1);
        await app.Tickets.ReplyAsync(t.Id, "On my way.", false, app.Tech1);

        var notes = await app.Db.Notifications.Where(n => n.UserId == app.Employee.Id).Select(n => n.Message).ToListAsync();
        Assert.Contains(notes, m => m.Contains("In Progress"));               // NTF-3
        Assert.Contains(notes, m => m.Contains("New reply"));
    }

    [Fact]
    public async Task Previous_technician_notification_after_reassignment_has_no_ticket_link()
    {
        using var app = await TestApp.CreateAsync();
        var t = await app.SubmitAsync(app.Employee);
        await app.Tickets.ClaimAsync(t.Id, app.Tech1);

        await app.Tickets.AssignAsync(t.Id, app.Tech2.Id, app.Admin);

        var note = await app.Db.Notifications.SingleAsync(n => n.UserId == app.Tech1.Id && n.Message.Contains("reassigned"));
        Assert.Null(note.TicketId);   // Tech1 can no longer open the ticket, so no link to an Access denied page
        Assert.False(TicketService.CanView(await app.ReloadAsync(t.Id), app.Tech1));
    }
}
