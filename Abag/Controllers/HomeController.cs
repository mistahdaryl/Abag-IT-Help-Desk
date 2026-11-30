using System.Diagnostics;
using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

public class HomeController : AbagController
{
    private readonly AbagDbContext _db;
    private readonly TicketService _tickets;

    public HomeController(AbagDbContext db, TicketService tickets)
    {
        _db = db;
        _tickets = tickets;
    }

    /// <summary>Role-based Home page shell; sections load from Overview with placeholders (SRS 4.5).</summary>
    public IActionResult Index() => View();

    /// <summary>Dashboard figures, calculated from real records (DSH-5). Returned as a partial for AJAX.</summary>
    public async Task<IActionResult> Overview()
    {
        var me = Me;
        var now = DateTime.UtcNow;
        var vm = new DashboardViewModel { Role = me.Role, FirstName = Ui.FirstName(me.Name) };

        // Employees: their own tickets. Technicians: assigned to them. Administrators: everything.
        IQueryable<Ticket> scope = me.IsAdmin ? _db.Tickets
            : me.IsTechnician ? _db.Tickets.Where(t => t.AssignedTechnicianId == me.Id)
            : _db.Tickets.Where(t => t.RequesterId == me.Id);

        var rows = await scope.AsNoTracking()
            .Select(t => new { t.Id, t.Status, t.Priority, t.CreatedAt, t.ResolvedAt, t.FirstResponseAt, t.AssignedTechnicianId })
            .ToListAsync();

        bool Active(TicketStatus s) => s != TicketStatus.Resolved && s != TicketStatus.Closed;

        vm.Total = rows.Count;
        vm.Done = rows.Count(r => !Active(r.Status));
        foreach (var s in TicketRules.FlowOrder) vm.StatusMix[s] = rows.Count(r => r.Status == s);
        foreach (var p in Enum.GetValues<TicketPriority>()) vm.PriorityMix[p] = rows.Count(r => r.Priority == p && Active(r.Status));

        // The 14-day chart and the priority breakdown are help-desk figures: administrators only.
        if (me.IsAdmin)
        {
            var start = DateTime.Today.AddDays(-13);
            vm.Daily = Enumerable.Range(0, 14).Select(i =>
            {
                var day = start.AddDays(i);
                return new DayBar(day,
                    rows.Count(r => r.CreatedAt.ToLocalTime().Date == day),
                    rows.Count(r => r.ResolvedAt.HasValue && r.ResolvedAt.Value.ToLocalTime().Date == day));
            }).ToList();
        }

        if (me.IsAdmin)
        {
            var overdue = rows.Count(r => Active(r.Status) && r.FirstResponseAt == null && now > TicketRules.ResponseDue(r.CreatedAt, r.Priority));
            vm.Cards.Add(new StatCard("Open tickets", rows.Count(r => Active(r.Status)), "inbox", "Not yet resolved", "/Tickets?status=active"));
            vm.Cards.Add(new StatCard("Unassigned", rows.Count(r => Active(r.Status) && r.AssignedTechnicianId == null), "user-plus", "Waiting for a technician", "/Tickets?tech=none&status=active", "warn"));
            vm.Cards.Add(new StatCard("Past response target", overdue, "clock", "No reply yet, target passed", "/Tickets?status=active&sort=oldest", overdue > 0 ? "danger" : "neutral"));
            vm.Cards.Add(new StatCard("Resolved this week", rows.Count(r => r.ResolvedAt >= now.AddDays(-7)), "check-circle", "Last 7 days", "/Tickets?status=Resolved", "good"));
            vm.Workload = await _tickets.GetWorkloadAsync(now.AddDays(-7));
        }
        else if (me.IsTechnician)
        {
            var unassigned = await _db.Tickets.CountAsync(t => t.AssignedTechnicianId == null && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed);
            vm.Cards.Add(new StatCard("Assigned to me", rows.Count(r => Active(r.Status)), "inbox", "Still open", "/Tickets?tech=me&status=active"));
            vm.Cards.Add(new StatCard("Unassigned queue", unassigned, "user-plus", "Ready to claim", "/Tickets?tech=none&status=active", unassigned > 0 ? "warn" : "neutral"));
            vm.Cards.Add(new StatCard("Urgent on my plate", rows.Count(r => Active(r.Status) && r.Priority >= TicketPriority.High), "flame", "High and Critical", "/Tickets?tech=me&status=active&sort=priority", "danger"));
            vm.Cards.Add(new StatCard("Resolved this week", rows.Count(r => r.ResolvedAt >= now.AddDays(-7)), "check-circle", "By you, last 7 days", "/Tickets?tech=me&status=Resolved", "good"));
        }
        else
        {
            // Employees see three simple states: open (anything IT hasn't finished), resolved, closed.
            var waiting = vm.StatusMix[TicketStatus.WaitingOnUser];
            vm.Cards.Add(new StatCard("Open", vm.OpenCount, "circle-dot", "Waiting for IT or being worked on", "/Tickets?status=active"));
            vm.Cards.Add(new StatCard("Needs your reply", waiting, "hourglass", "IT is waiting on you", "/Tickets?status=WaitingOnUser", waiting > 0 ? "warn" : "neutral"));
            vm.Cards.Add(new StatCard("Resolved", vm.StatusMix[TicketStatus.Resolved], "check-circle", "Please confirm the fix", "/Tickets?status=Resolved", "good"));
            vm.Cards.Add(new StatCard("Closed", vm.StatusMix[TicketStatus.Closed], "lock", "Confirmed fixed", "/Tickets?status=Closed"));
        }

        // DSH-3 recent activity. Internal notes are hidden from employees.
        IQueryable<Ticket> feedScope = me.IsAdmin ? _db.Tickets : _tickets.Visible(me);
        if (me.IsTechnician && !me.IsAdmin) feedScope = _db.Tickets.Where(t => t.AssignedTechnicianId == me.Id || t.RequesterId == me.Id);
        var feed = from a in _db.TicketActivities
                   join t in feedScope on a.TicketId equals t.Id
                   join u in _db.Users on a.ActorId equals u.Id
                   where me.IsStaff || a.Action != ActivityTypes.InternalNote
                   orderby a.CreatedAt descending
                   select new RecentItem
                   {
                       TicketId = t.Id, TicketTitle = t.Title, ActorName = u.Id == me.Id ? "You" : u.FullName,
                       Action = a.Action, OldValue = a.OldValue, NewValue = a.NewValue, When = a.CreatedAt
                   };
        vm.Recent = await feed.Take(8).ToListAsync();

        return PartialView("_Overview", vm);
    }

    /// <summary>About/Contact page: what Abag is, who built it, and a contact form. Open to everyone.</summary>
    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> About()
    {
        var form = new ContactMessage();
        if (User.Identity?.IsAuthenticated == true)
        {
            form.Name = Me.Name;
            form.Email = Me.Email;
        }
        return View(await BuildAboutAsync(form));
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Contact([Bind(Prefix = "Form")] ContactMessage m)
    {
        if (!ModelState.IsValid) return View("About", await BuildAboutAsync(m));

        _db.ContactMessages.Add(new ContactMessage
        {
            Name = m.Name.Trim(), Email = m.Email.Trim(), Subject = m.Subject.Trim(), Message = m.Message.Trim(),
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        Toast("Thanks! Your message was sent to the help desk team.");
        return RedirectToAction(nameof(About));
    }

    private async Task<AboutViewModel> BuildAboutAsync(ContactMessage form) => new()
    {
        Form = form,
        TicketCount = await _db.Tickets.CountAsync(),
        ResolvedCount = await _db.Tickets.CountAsync(t => t.Status == TicketStatus.Resolved || t.Status == TicketStatus.Closed),
        TechnicianCount = await (from t in _db.Technicians
                                 join u in _db.Users on t.UserId equals u.Id
                                 where u.IsActive
                                 select t).CountAsync(),
        CategoryCount = await _db.Categories.CountAsync(c => c.IsActive)
    };

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        ViewData["RequestId"] = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
        return View();
    }

    [AllowAnonymous]
    [Route("Home/Status/{code:int}")]
    public IActionResult Status(int code)
    {
        Response.StatusCode = code;
        ViewData["Code"] = code;
        return View();
    }
}
