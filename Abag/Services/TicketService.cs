using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Abag.Services;

/// <summary>
/// All ticket rules live here so every controller and AJAX endpoint enforces them the same way
/// (SRS 4.2–4.4, 4.10 and business rules BR-1 to BR-7).
/// </summary>
public class TicketService
{
    public const int PageSize = 10;

    private readonly AbagDbContext _db;
    private readonly NotificationService _notify;
    private readonly AuditService _audit;
    private readonly UserManager<ApplicationUser> _users;

    public TicketService(AbagDbContext db, NotificationService notify, AuditService audit, UserManager<ApplicationUser> users)
    {
        _db = db;
        _notify = notify;
        _audit = audit;
        _users = users;
    }

    // ---------- Visibility and permissions (BR-3, BR-4, BR-6, BR-7) ----------

    /// <summary>Tickets the user is allowed to see, whatever filter is applied (FLT-4).</summary>
    public IQueryable<Ticket> Visible(Actor a)
    {
        var q = _db.Tickets.AsQueryable();
        if (a.IsAdmin) return q;
        if (a.IsTechnician)
            return q.Where(t => t.AssignedTechnicianId == a.Id || t.AssignedTechnicianId == null || t.RequesterId == a.Id);
        return q.Where(t => t.RequesterId == a.Id);
    }

    public static bool CanView(Ticket t, Actor a) =>
        a.IsAdmin || t.RequesterId == a.Id ||
        (a.IsTechnician && (t.AssignedTechnicianId == null || t.AssignedTechnicianId == a.Id));

    /// <summary>Staff who may change status/priority: administrators, or a technician on an unassigned or own ticket.</summary>
    public static bool CanWork(Ticket t, Actor a) =>
        a.IsAdmin || (a.IsTechnician && (t.AssignedTechnicianId == null || t.AssignedTechnicianId == a.Id));

    /// <summary>TRK-4: requester, assigned technician and administrators post public replies.</summary>
    public static bool CanReply(Ticket t, Actor a) =>
        t.Status != TicketStatus.Closed &&
        (t.RequesterId == a.Id || a.IsAdmin || (a.IsTechnician && t.AssignedTechnicianId == a.Id));

    public static bool CanNote(Ticket t, Actor a) => t.Status != TicketStatus.Closed && a.IsStaff && CanWork(t, a);

    public static bool CanClaim(Ticket t, Actor a) =>
        a.IsTechnician && t.AssignedTechnicianId == null && t.Status != TicketStatus.Closed;

    public static bool CanRequesterAct(Ticket t, Actor a) => t.RequesterId == a.Id && t.Status == TicketStatus.Resolved;

    public static List<TicketStatus> AllowedStatuses(Ticket t, Actor a) =>
        CanWork(t, a) ? TicketRules.StaffTargets(t.Status, a.IsAdmin) : new List<TicketStatus>();

    // ---------- Commands ----------

    public async Task<Ticket> CreateAsync(Actor a, TicketCreateViewModel m)
    {
        var now = DateTime.UtcNow;
        var t = new Ticket
        {
            Title = m.Title.Trim(),
            Description = m.Description.Trim(),
            CategoryId = m.CategoryId!.Value,
            Priority = m.Priority!.Value,
            Status = TicketStatus.Open, // BR-2
            RequesterId = a.Id,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.Tickets.Add(t);
        await _db.SaveChangesAsync();

        AddActivity(t, a, ActivityTypes.Created, null, TicketStatus.Open.ToString());
        _audit.Add("TicketCreated", $"{Ui.TicketNo(t.Id)} \"{t.Title}\" ({t.Priority})");
        await _db.SaveChangesAsync();
        return t;
    }

    /// <param name="resolution">Required when moving to Resolved: how the problem was fixed.</param>
    public async Task<OpResult> ChangeStatusAsync(int id, TicketStatus to, Guid? version, Actor a, string? resolution = null)
    {
        if (!Enum.IsDefined(to)) return OpResult.Fail("Choose a valid status.");
        resolution = resolution?.Trim();
        if (to == TicketStatus.Resolved)
        {
            if (string.IsNullOrEmpty(resolution))
                return OpResult.Fail("Describe how the problem was fixed before marking the ticket Resolved.");
            if (resolution.Length > 2000)
                return OpResult.Fail("Keep the resolution under 2,000 characters.");
        }

        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (!CanView(t, a)) return OpResult.Forbidden();
        if (version.HasValue && t.Version != version.Value) return OpResult.Conflict();
        if (!CanWork(t, a))
            return OpResult.Forbidden("Only the assigned technician or an administrator can change this ticket's status.");
        if (!TicketRules.CanStaffMove(t.Status, to, a.IsAdmin))
            return OpResult.Fail($"A ticket can't move from {t.Status.Label()} to {to.Label()}.");

        var claimed = false;
        if (a.IsTechnician && !a.IsAdmin && t.AssignedTechnicianId is null)
        {
            // A technician who starts work on an unassigned ticket takes it.
            t.AssignedTechnicianId = a.Id;
            AddActivity(t, a, ActivityTypes.Claimed, null, a.Name);
            _notify.Notify(t.RequesterId == a.Id ? null : t.RequesterId, t.Id, $"Your ticket {Ui.TicketNo(t.Id)} was picked up by {a.Name}.");
            claimed = true;
        }

        var from = t.Status;
        if (to == TicketStatus.Resolved)
        {
            // Resolution record: kept on the ticket and posted on the timeline so the requester sees it.
            t.ResolutionSummary = resolution;
            _db.TicketComments.Add(new TicketComment
            {
                TicketId = t.Id, AuthorId = a.Id, Body = "Resolution: " + resolution, IsInternal = false, CreatedAt = DateTime.UtcNow
            });
            AddActivity(t, a, ActivityTypes.Resolved, null, null);
        }
        ApplyStatus(t, to, a, isReopen: to == TicketStatus.Open);
        _audit.Add("TicketStatusChanged", $"{Ui.TicketNo(t.Id)}: {from.Label()} → {to.Label()}");

        return await SaveAsync(t, version, claimed
            ? $"You claimed ticket {Ui.TicketNo(t.Id)} and set it to {to.Label()}."
            : $"Ticket {Ui.TicketNo(t.Id)} is now {to.Label()}.");
    }

    public async Task<OpResult> ClaimAsync(int id, Actor a)
    {
        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (!a.IsTechnician) return OpResult.Forbidden("Only technicians can claim tickets.");
        if (t.AssignedTechnicianId is not null)
            return OpResult.Fail(t.AssignedTechnicianId == a.Id
                ? "This ticket is already yours."
                : $"This ticket was already claimed by {t.AssignedTechnician?.FullName}.", 409);
        if (t.Status == TicketStatus.Closed) return OpResult.Fail("Closed tickets can't be claimed.");

        t.AssignedTechnicianId = a.Id;
        AddActivity(t, a, ActivityTypes.Claimed, null, a.Name);
        if (t.RequesterId != a.Id)
            _notify.Notify(t.RequesterId, t.Id, $"Your ticket {Ui.TicketNo(t.Id)} was picked up by {a.Name}.");
        _audit.Add("TicketClaimed", $"{Ui.TicketNo(t.Id)} claimed by {a.Name}");

        return await SaveAsync(t, null, $"Ticket {Ui.TicketNo(t.Id)} is now assigned to you.");
    }

    /// <summary>ASG-3 / BR-4: only administrators assign and reassign. Empty technician id returns it to the queue.</summary>
    public async Task<OpResult> AssignAsync(int id, string? technicianId, Actor a)
    {
        if (!a.IsAdmin) return OpResult.Forbidden("Only administrators can assign or reassign tickets.");
        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (t.Status == TicketStatus.Closed) return OpResult.Fail("Closed tickets are read-only. Reopen it first.");

        var oldTech = t.AssignedTechnician;
        if (string.IsNullOrEmpty(technicianId))
        {
            if (oldTech is null) return OpResult.Fail("This ticket is already unassigned.");
            t.AssignedTechnicianId = null;
            AddActivity(t, a, ActivityTypes.Unassigned, oldTech.FullName, null);
            _notify.Notify(oldTech.Id, t.Id, $"Ticket {Ui.TicketNo(t.Id)} was returned to the queue.");
            _audit.Add("TicketUnassigned", $"{Ui.TicketNo(t.Id)} returned to queue (was {oldTech.FullName})");
            return await SaveAsync(t, null, $"Ticket {Ui.TicketNo(t.Id)} is back in the unassigned queue.");
        }

        if (technicianId == t.AssignedTechnicianId)
            return OpResult.Fail($"This ticket is already assigned to {oldTech?.FullName}.");

        var tech = await _users.FindByIdAsync(technicianId);
        if (tech is null || !tech.IsActive || !await _users.IsInRoleAsync(tech, Roles.Technician))
            return OpResult.Fail("Choose an active technician.");

        t.AssignedTechnicianId = tech.Id;
        if (oldTech is null)
            AddActivity(t, a, ActivityTypes.Assigned, null, tech.FullName);
        else
        {
            AddActivity(t, a, ActivityTypes.Reassigned, oldTech.FullName, tech.FullName);
            // No ticket link: the previous technician can no longer open it (it would show Access denied).
            _notify.Notify(oldTech.Id, null, $"Ticket {Ui.TicketNo(t.Id)} \"{Short(t.Title)}\" was reassigned to {tech.FullName}.");
        }
        _notify.Notify(tech.Id, t.Id, $"Ticket {Ui.TicketNo(t.Id)} \"{Short(t.Title)}\" has been assigned to you."); // NTF-4
        _notify.Notify(t.RequesterId, t.Id, $"Your ticket {Ui.TicketNo(t.Id)} was assigned to {tech.FullName}.");   // NTF-3
        _audit.Add(oldTech is null ? "TicketAssigned" : "TicketReassigned",
            $"{Ui.TicketNo(t.Id)} → {tech.FullName}" + (oldTech is null ? "" : $" (was {oldTech.FullName})"));

        return await SaveAsync(t, null, $"Ticket {Ui.TicketNo(t.Id)} assigned to {tech.FullName}.");
    }

    public async Task<OpResult> ReplyAsync(int id, string body, bool isInternal, Actor a)
    {
        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (!CanView(t, a)) return OpResult.Forbidden();
        if (t.Status == TicketStatus.Closed)
            return OpResult.Fail("This ticket is closed and read-only.");

        if (isInternal)
        {
            if (!CanNote(t, a)) return OpResult.Forbidden("Only technicians and administrators can add internal notes.");
        }
        else if (!CanReply(t, a))
        {
            return OpResult.Forbidden("Claim the ticket first to reply to the requester.");
        }

        var now = DateTime.UtcNow;
        _db.TicketComments.Add(new TicketComment
        {
            TicketId = t.Id, AuthorId = a.Id, Body = body.Trim(), IsInternal = isInternal, CreatedAt = now
        });
        AddActivity(t, a, isInternal ? ActivityTypes.InternalNote : ActivityTypes.Replied, null, null);

        var message = isInternal ? "Internal note added." : "Reply sent.";
        if (!isInternal)
        {
            if (a.Id == t.RequesterId)
            {
                // BR-5: a requester reply on a ticket that is Waiting on User returns it to In Progress.
                if (t.Status == TicketStatus.WaitingOnUser)
                {
                    ApplyStatus(t, TicketStatus.InProgress, a, isReopen: false, notifyStaff: false);
                    message = "Reply sent. Your ticket is back In Progress.";
                }
                _notify.Notify(t.AssignedTechnicianId, t.Id, $"{a.Name} replied on ticket {Ui.TicketNo(t.Id)}.");
            }
            else
            {
                if (a.IsStaff && t.FirstResponseAt is null) t.FirstResponseAt = now;
                _notify.Notify(t.RequesterId, t.Id, $"New reply from {a.Name} on your ticket {Ui.TicketNo(t.Id)}."); // NTF-3
                if (t.AssignedTechnicianId != a.Id)
                    _notify.Notify(t.AssignedTechnicianId, t.Id, $"{a.Name} replied on ticket {Ui.TicketNo(t.Id)}.");
            }
        }
        _audit.Add(isInternal ? "TicketNoteAdded" : "TicketReplied", Ui.TicketNo(t.Id));

        return await SaveAsync(t, null, message);
    }

    /// <summary>BR-6: the requester can reopen a Resolved ticket.</summary>
    public async Task<OpResult> ReopenAsync(int id, Actor a)
    {
        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (t.RequesterId != a.Id) return OpResult.Forbidden("Only the person who reported this ticket can reopen it.");
        if (t.Status != TicketStatus.Resolved)
            return OpResult.Fail(t.Status == TicketStatus.Closed
                ? "Closed tickets can only be reopened by an administrator."
                : "Only resolved tickets can be reopened.");

        ApplyStatus(t, TicketStatus.Open, a, isReopen: true);
        _audit.Add("TicketReopened", Ui.TicketNo(t.Id));
        return await SaveAsync(t, null, $"Ticket {Ui.TicketNo(t.Id)} reopened. IT has been notified.");
    }

    /// <summary>Requester confirms the fix (Resolved → Closed).</summary>
    public async Task<OpResult> ConfirmAsync(int id, Actor a)
    {
        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (!CanRequesterAct(t, a)) return OpResult.Fail("Only the requester can confirm a resolved ticket.");

        ApplyStatus(t, TicketStatus.Closed, a, isReopen: false);
        _audit.Add("TicketConfirmed", Ui.TicketNo(t.Id));
        return await SaveAsync(t, null, "Thanks for confirming. The ticket is now closed.");
    }

    public async Task<OpResult> ChangePriorityAsync(int id, TicketPriority priority, Guid? version, Actor a)
    {
        var t = await LoadAsync(id);
        if (t is null) return OpResult.NotFound();
        if (version.HasValue && t.Version != version.Value) return OpResult.Conflict();
        if (!a.IsStaff || !CanWork(t, a)) return OpResult.Forbidden("Only the assigned technician or an administrator can change priority.");
        if (t.Status == TicketStatus.Closed) return OpResult.Fail("This ticket is closed and read-only.");
        if (!Enum.IsDefined(priority)) return OpResult.Fail("Choose a valid priority.");
        if (t.Priority == priority) return OpResult.Fail($"Priority is already {priority}.");

        AddActivity(t, a, ActivityTypes.PriorityChanged, t.Priority.ToString(), priority.ToString());
        _audit.Add("TicketPriorityChanged", $"{Ui.TicketNo(t.Id)}: {t.Priority} → {priority}");
        t.Priority = priority;
        return await SaveAsync(t, version, $"Priority changed to {priority}.");
    }

    // ---------- Queries ----------

    public async Task<List<ApplicationUser>> GetTechniciansAsync(bool activeOnly = true)
    {
        var techs = await _users.GetUsersInRoleAsync(Roles.Technician);
        return techs.Where(u => !activeOnly || u.IsActive).OrderBy(u => u.FullName).ToList();
    }

    /// <summary>Active technicians with their IT personnel record and current open tickets, for the assign dialog.</summary>
    public async Task<List<TechnicianOption>> GetTechnicianOptionsAsync()
    {
        var techs = await GetTechniciansAsync();
        var ids = techs.Select(u => u.Id).ToList();
        var profiles = await _db.Technicians.AsNoTracking().Include(p => p.Specialization)
            .Where(p => ids.Contains(p.UserId)).ToListAsync();
        var open = await _db.Tickets.AsNoTracking()
            .Where(t => t.AssignedTechnicianId != null && ids.Contains(t.AssignedTechnicianId)
                        && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed)
            .Select(t => t.AssignedTechnicianId!).ToListAsync();
        return techs.Select(u => new TechnicianOption
        {
            User = u,
            Profile = profiles.FirstOrDefault(p => p.UserId == u.Id),
            OpenTickets = open.Count(x => x == u.Id)
        }).ToList();
    }

    /// <summary>Open tickets per technician (DSH-4, RPT-4).</summary>
    public async Task<List<WorkloadRow>> GetWorkloadAsync(DateTime resolvedSinceUtc)
    {
        var techs = await GetTechniciansAsync(activeOnly: false);
        var rows = await _db.Tickets.AsNoTracking()
            .Where(t => t.AssignedTechnicianId != null)
            .Select(t => new { t.AssignedTechnicianId, t.Status, t.Priority, t.ResolvedAt })
            .ToListAsync();

        bool Active(TicketStatus s) => s != TicketStatus.Resolved && s != TicketStatus.Closed;

        return techs
            .Select(u => new WorkloadRow
            {
                Id = u.Id,
                Name = u.FullName,
                IsActive = u.IsActive,
                Open = rows.Count(r => r.AssignedTechnicianId == u.Id && Active(r.Status)),
                Urgent = rows.Count(r => r.AssignedTechnicianId == u.Id && Active(r.Status) && r.Priority >= TicketPriority.High),
                ResolvedRecently = rows.Count(r => r.AssignedTechnicianId == u.Id && r.ResolvedAt >= resolvedSinceUtc)
            })
            .Where(w => w.IsActive || w.Open > 0)
            .OrderByDescending(w => w.Open).ThenBy(w => w.Name)
            .ToList();
    }

    // ---------- Helpers ----------

    private Task<Ticket?> LoadAsync(int id) =>
        _db.Tickets.Include(t => t.AssignedTechnician).FirstOrDefaultAsync(t => t.Id == id);

    private void ApplyStatus(Ticket t, TicketStatus to, Actor a, bool isReopen, bool notifyStaff = true)
    {
        var from = t.Status;
        var now = DateTime.UtcNow;
        AddActivity(t, a, isReopen ? ActivityTypes.Reopened : ActivityTypes.StatusChanged, from.ToString(), to.ToString());

        t.Status = to;
        switch (to)
        {
            case TicketStatus.Resolved:
                t.ResolvedAt = now; // ASG-6
                t.ClosedAt = null;
                break;
            case TicketStatus.Closed:
                t.ClosedAt = now;
                break;
            default:
                t.ResolvedAt = null;
                t.ClosedAt = null;
                break;
        }

        if (a.IsStaff && t.RequesterId != a.Id && t.FirstResponseAt is null) t.FirstResponseAt = now;

        if (t.RequesterId != a.Id)
            _notify.Notify(t.RequesterId, t.Id, $"Your ticket {Ui.TicketNo(t.Id)} is now {to.Label()}.");
        if (notifyStaff && t.AssignedTechnicianId is not null && t.AssignedTechnicianId != a.Id)
            _notify.Notify(t.AssignedTechnicianId, t.Id, isReopen
                ? $"Ticket {Ui.TicketNo(t.Id)} was reopened by {a.Name}."
                : $"Ticket {Ui.TicketNo(t.Id)} was moved to {to.Label()} by {a.Name}.");
    }

    private void AddActivity(Ticket t, Actor a, string action, string? oldValue, string? newValue) =>
        _db.TicketActivities.Add(new TicketActivity
        {
            TicketId = t.Id, ActorId = a.Id, Action = action, OldValue = oldValue, NewValue = newValue, CreatedAt = DateTime.UtcNow
        });

    private async Task<OpResult> SaveAsync(Ticket t, Guid? expectedVersion, string successMessage)
    {
        if (expectedVersion.HasValue)
            _db.Entry(t).Property(x => x.Version).OriginalValue = expectedVersion.Value;
        t.Version = Guid.NewGuid();
        t.UpdatedAt = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync();
            return OpResult.Success(successMessage);
        }
        catch (DbUpdateConcurrencyException)
        {
            return OpResult.Conflict();
        }
    }

    private static string Short(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
