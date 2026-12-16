using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Abag.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

public class TicketsController : AbagController
{
    private readonly AbagDbContext _db;
    private readonly TicketService _tickets;
    private readonly TriageService _triage;

    public TicketsController(AbagDbContext db, TicketService tickets, TriageService triage)
    {
        _db = db;
        _tickets = tickets;
        _triage = triage;
    }

    // ---------- List: My tickets / My queue / All tickets (SRS 4.3, 4.4, 4.6) ----------

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] TicketFilter f)
    {
        var me = Me;
        var vm = new TicketListViewModel
        {
            Mode = me.IsAdmin ? "admin" : me.IsTechnician ? "technician" : "employee",
            Filter = f
        };
        f.Status ??= vm.DefaultStatus;
        f.Sort ??= vm.IsStaff ? "priority" : "updated";

        var q = _tickets.Visible(me).AsNoTracking()
            .Include(t => t.Category).Include(t => t.Requester).Include(t => t.AssignedTechnician)
            .AsQueryable();

        // FLT-1: ticket number, subject and description
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var term = f.Q.Trim().ToLower();
            var digits = term.TrimStart('#');
            if (int.TryParse(digits, out var number))
                q = q.Where(t => t.Id == number || t.Title.ToLower().Contains(term) || t.Description.ToLower().Contains(term));
            else
                q = q.Where(t => t.Title.ToLower().Contains(term) || t.Description.ToLower().Contains(term));
        }

        // FLT-2: status, priority, category, technician
        if (f.Status == "active")
            q = q.Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed);
        else if (Enum.TryParse<TicketStatus>(f.Status, out var status))
            q = q.Where(t => t.Status == status);

        if (f.Priority.HasValue) q = q.Where(t => t.Priority == f.Priority.Value);
        if (f.CategoryId.HasValue) q = q.Where(t => t.CategoryId == f.CategoryId.Value);

        if (me.IsStaff && !string.IsNullOrEmpty(f.Tech))
        {
            if (f.Tech == "me") q = q.Where(t => t.AssignedTechnicianId == me.Id);
            else if (f.Tech == "none") q = q.Where(t => t.AssignedTechnicianId == null);
            else if (me.IsAdmin) q = q.Where(t => t.AssignedTechnicianId == f.Tech);
        }

        // ASG-1: urgent first, then by age
        q = f.Sort switch
        {
            "newest" => q.OrderByDescending(t => t.CreatedAt),
            "oldest" => q.OrderBy(t => t.CreatedAt),
            "updated" => q.OrderByDescending(t => t.UpdatedAt),
            _ => q.OrderByDescending(t => t.Priority).ThenBy(t => t.CreatedAt)
        };

        vm.TotalCount = await q.CountAsync();
        vm.TotalPages = Math.Max(1, (int)Math.Ceiling(vm.TotalCount / (double)TicketService.PageSize));
        vm.Page = Math.Clamp(f.Page, 1, vm.TotalPages);
        var now = DateTime.UtcNow;
        vm.Items = (await q.Skip((vm.Page - 1) * TicketService.PageSize).Take(TicketService.PageSize).ToListAsync())
            .Select(t => new TicketRow
            {
                Ticket = t,
                ResponseDue = TicketRules.ResponseDue(t.CreatedAt, t.Priority),
                ResponseOverdue = TicketRules.IsResponseOverdue(t, now)
            }).ToList();

        if (IsAjax) return PartialView("_TicketList", vm);

        vm.Categories = await _db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
        if (me.IsAdmin) vm.Technicians = await _tickets.GetTechniciansAsync(activeOnly: false);
        if (me.IsTechnician && !me.IsAdmin)
        {
            var active = _db.Tickets.Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed);
            vm.AssignedToMe = await active.CountAsync(t => t.AssignedTechnicianId == me.Id);
            vm.Unassigned = await active.CountAsync(t => t.AssignedTechnicianId == null);
            vm.Urgent = await active.CountAsync(t => (t.AssignedTechnicianId == me.Id || t.AssignedTechnicianId == null) && t.Priority >= TicketPriority.High);
        }
        return View(vm);
    }

    // ---------- Submit (SRS 4.2) ----------

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var vm = new TicketCreateViewModel();
        await FillCategoriesAsync(vm);
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(TicketCreateViewModel m)
    {
        // TKT-6: only active categories
        if (m.CategoryId.HasValue && !await _db.Categories.AnyAsync(c => c.Id == m.CategoryId && c.IsActive))
            ModelState.AddModelError(nameof(m.CategoryId), "That category is no longer available. Choose another one.");

        if (m.Priority.HasValue && !Enum.IsDefined(m.Priority.Value))
            ModelState.AddModelError(nameof(m.Priority), "Choose how urgent this is.");

        if (!ModelState.IsValid)
        {
            await FillCategoriesAsync(m);
            return View(m);
        }

        var ticket = await _tickets.CreateAsync(Me, m);
        Toast($"Ticket {Ui.TicketNo(ticket.Id)} submitted. IT will pick it up soon."); // TKT-5
        return RedirectToAction(nameof(Details), new { id = ticket.Id });
    }

    /// <summary>AI triage (AJAX): suggests category, priority and first steps from what the employee typed.</summary>
    [HttpPost]
    public async Task<IActionResult> Suggest(string? title, string? description, CancellationToken ct)
    {
        title = title?.Trim() ?? "";
        description = description?.Trim() ?? "";
        if (title.Length + description.Length < 10)
        {
            Response.StatusCode = 400;
            return Json(new { ok = false, message = "Write a subject and a short description first, then ask for a suggestion." });
        }
        if (title.Length > 150) title = title[..150];
        if (description.Length > 4000) description = description[..4000];

        var s = await _triage.SuggestAsync(title, description, ct);
        return Json(new
        {
            ok = true,
            source = s.Source,
            categoryId = s.CategoryId,
            categoryName = s.CategoryName,
            priority = s.Priority?.ToString(),
            reason = s.Reason,
            steps = s.Steps
        });
    }

    // ---------- Details / workspace ----------

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var me = Me;
        var t = await _db.Tickets
            .Include(x => x.Category).Include(x => x.Requester).Include(x => x.AssignedTechnician)
            .Include(x => x.Comments.Where(c => me.IsStaff || !c.IsInternal)).ThenInclude(c => c.Author)
            .Include(x => x.Activities).ThenInclude(a => a.Actor)
            .AsSplitQuery()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (t is null) return NotFound();
        if (!TicketService.CanView(t, me)) return Forbid(); // SRS 5.3: employees can't open other tickets by URL

        var staffIds = new HashSet<string>(await StaffIdsAsync());

        var timeline = new List<TimelineItem>();
        foreach (var c in t.Comments)
        {
            if (c.IsInternal && !me.IsStaff) continue; // TRK-5 / BR-7
            timeline.Add(new TimelineItem
            {
                When = c.CreatedAt,
                Kind = c.IsInternal ? "note" : "reply",
                ActorName = c.Author?.FullName ?? "Unknown",
                ActorIsStaff = staffIds.Contains(c.AuthorId),
                Text = c.Body,
                Icon = c.IsInternal ? "note" : "message"
            });
        }
        foreach (var a in t.Activities)
        {
            if (a.Action is ActivityTypes.Replied or ActivityTypes.InternalNote or ActivityTypes.Resolved) continue; // shown as the message itself
            timeline.Add(new TimelineItem
            {
                When = a.CreatedAt,
                Kind = "event",
                Stage = TimelineItem.StageFor(a),
                ActorName = a.Actor?.FullName ?? "Unknown",
                ActorIsStaff = staffIds.Contains(a.ActorId),
                Text = Ui.Describe(a.Action, a.OldValue, a.NewValue),
                Icon = Ui.ActivityIcon(a.Action)
            });
        }

        var vm = new TicketDetailsViewModel
        {
            Ticket = t,
            Timeline = timeline.OrderBy(i => i.When).ToList(),
            IsStaff = me.IsStaff,
            IsAdmin = me.IsAdmin,
            IsRequester = t.RequesterId == me.Id,
            CanWork = TicketService.CanWork(t, me),
            CanClaim = TicketService.CanClaim(t, me),
            CanAssign = me.IsAdmin && t.Status != TicketStatus.Closed,
            CanReply = TicketService.CanReply(t, me),
            CanNote = TicketService.CanNote(t, me),
            CanReopen = TicketService.CanRequesterAct(t, me),
            CanConfirm = TicketService.CanRequesterAct(t, me),
            CanChangePriority = me.IsStaff && TicketService.CanWork(t, me) && t.Status != TicketStatus.Closed,
            AllowedStatuses = TicketService.AllowedStatuses(t, me),
            ResponseDue = TicketRules.ResponseDue(t.CreatedAt, t.Priority),
            ResponseOverdue = TicketRules.IsResponseOverdue(t, DateTime.UtcNow)
        };
        if (vm.CanAssign) vm.Technicians = await _tickets.GetTechnicianOptionsAsync();

        // Opening a ticket marks its notifications as read.
        var unread = await _db.Notifications.Where(n => n.UserId == me.Id && n.TicketId == id && !n.IsRead).ToListAsync();
        if (unread.Count > 0)
        {
            unread.ForEach(n => n.IsRead = true);
            await _db.SaveChangesAsync();
        }

        return View(vm);
    }

    // ---------- AJAX actions (ASG-5: saved without a full page reload) ----------

    [HttpPost]
    public async Task<IActionResult> ChangeStatus(int id, TicketStatus status, Guid? version, string? resolution)
    {
        // An unknown value (e.g. status=99) fails model binding and would otherwise default to Open.
        if (!ModelState.IsValid) return Result(OpResult.Fail("Choose a valid status."));
        return Result(await _tickets.ChangeStatusAsync(id, status, version, Me, resolution));
    }

    [HttpPost]
    public async Task<IActionResult> ChangePriority(int id, TicketPriority priority, Guid? version)
    {
        // Same as above: an unknown value would otherwise silently become Low.
        if (!ModelState.IsValid) return Result(OpResult.Fail("Choose a valid priority."));
        return Result(await _tickets.ChangePriorityAsync(id, priority, version, Me));
    }

    [HttpPost]
    public async Task<IActionResult> Claim(int id) => Result(await _tickets.ClaimAsync(id, Me));

    [HttpPost]
    public async Task<IActionResult> Assign(int id, string? technicianId) =>
        Result(await _tickets.AssignAsync(id, technicianId, Me));

    [HttpPost]
    public async Task<IActionResult> Reply(int id, ReplyInput input)
    {
        if (!ModelState.IsValid) return Result(OpResult.Fail(FirstError()));
        return Result(await _tickets.ReplyAsync(id, input.Body, input.IsInternal, Me));
    }

    [HttpPost]
    public async Task<IActionResult> Reopen(int id) => Result(await _tickets.ReopenAsync(id, Me));

    [HttpPost]
    public async Task<IActionResult> Confirm(int id) => Result(await _tickets.ConfirmAsync(id, Me));

    // ---------- Helpers ----------

    private async Task FillCategoriesAsync(TicketCreateViewModel vm)
    {
        vm.Categories = await _db.Categories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new SelectListItem(c.Name, c.Id.ToString()))
            .ToListAsync();
    }

    private async Task<List<string>> StaffIdsAsync() =>
        await (from ur in _db.UserRoles
               join r in _db.Roles on ur.RoleId equals r.Id
               where r.Name == Roles.Administrator || r.Name == Roles.Technician
               select ur.UserId).ToListAsync();
}
