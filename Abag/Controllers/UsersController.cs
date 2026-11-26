using System.Security.Cryptography;
using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

/// <summary>User and Technician Management (SRS 4.7). Administrators only.</summary>
[Authorize(Roles = Roles.Administrator)]
public class UsersController : AbagController
{
    private const int PageSize = 12;
    private readonly AbagDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly AuditService _audit;
    private readonly NotificationService _notify;
    private readonly SignInManager<ApplicationUser> _signIn;

    public UsersController(AbagDbContext db, UserManager<ApplicationUser> users, AuditService audit,
        NotificationService notify, SignInManager<ApplicationUser> signIn)
    {
        _db = db;
        _users = users;
        _audit = audit;
        _notify = notify;
        _signIn = signIn;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? q, string? role, string? status, int page = 1)
    {
        var roleMap = await RoleMapAsync();
        var query = _db.Users.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(u => u.FullName.ToLower().Contains(term) || (u.Email != null && u.Email.ToLower().Contains(term)));
        }
        if (!string.IsNullOrEmpty(role) && Roles.All.Contains(role))
        {
            var ids = roleMap.Where(kv => kv.Value == role).Select(kv => kv.Key).ToList();
            query = query.Where(u => ids.Contains(u.Id));
        }
        if (status == "active") query = query.Where(u => u.IsActive);
        else if (status == "inactive") query = query.Where(u => !u.IsActive);

        var vm = new UserListViewModel { Q = q, Role = role, Status = status, CurrentUserId = Me.Id };
        vm.TotalCount = await query.CountAsync();
        vm.TotalPages = Math.Max(1, (int)Math.Ceiling(vm.TotalCount / (double)PageSize));
        vm.Page = Math.Clamp(page, 1, vm.TotalPages);

        var pageUsers = await query.OrderBy(u => u.FullName)
            .Skip((vm.Page - 1) * PageSize).Take(PageSize).ToListAsync();
        var pageIds = pageUsers.Select(u => u.Id).ToList();
        var counts = await _db.Tickets.AsNoTracking()
            .Where(t => pageIds.Contains(t.RequesterId) || (t.AssignedTechnicianId != null && pageIds.Contains(t.AssignedTechnicianId)))
            .Select(t => new { t.RequesterId, t.AssignedTechnicianId })
            .ToListAsync();

        var profiles = await _db.Technicians.AsNoTracking().Include(p => p.Specialization)
            .Where(p => pageIds.Contains(p.UserId)).ToListAsync();

        var now = DateTimeOffset.UtcNow;
        vm.Items = pageUsers.Select(u => new UserRow
        {
            Id = u.Id,
            FullName = u.FullName,
            Email = u.Email ?? "",
            Role = roleMap.GetValueOrDefault(u.Id, Roles.Employee),
            IsActive = u.IsActive,
            IsLockedOut = u.LockoutEnd.HasValue && u.LockoutEnd.Value > now,
            MustChangePassword = u.MustChangePassword,
            CreatedAt = u.CreatedAt,
            TicketCount = counts.Count(c => c.RequesterId == u.Id || c.AssignedTechnicianId == u.Id),
            Specialization = profiles.FirstOrDefault(p => p.UserId == u.Id)?.Specialization?.Name,
            Availability = profiles.FirstOrDefault(p => p.UserId == u.Id)?.Availability
        }).ToList();

        if (IsAjax) return PartialView("_UserList", vm);
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Create() => View("Form", await WithCategoriesAsync(new UserFormViewModel()));

    [HttpPost]
    public async Task<IActionResult> Create(UserFormViewModel m)
    {
        if (!Roles.All.Contains(m.Role)) ModelState.AddModelError(nameof(m.Role), "Choose a role.");
        if (string.IsNullOrWhiteSpace(m.Password))
            ModelState.AddModelError(nameof(m.Password), "Set a temporary password.");
        await ValidateTechnicianAsync(m);
        if (!ModelState.IsValid) return View("Form", await WithCategoriesAsync(m));

        var user = new ApplicationUser
        {
            FullName = m.FullName.Trim(),
            Email = m.Email.Trim(),
            UserName = m.Email.Trim(),
            EmailConfirmed = true,
            MustChangePassword = true
        };
        var result = await _users.CreateAsync(user, m.Password!);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors.DistinctBy(AccountController.Friendly))
                ModelState.AddModelError(e.Code.StartsWith("Password") ? nameof(m.Password) : nameof(m.Email), AccountController.Friendly(e));
            return View("Form", await WithCategoriesAsync(m));
        }
        await _users.AddToRoleAsync(user, m.Role);
        await SyncTechnicianAsync(user, m);
        await _audit.LogAsync("UserCreated", $"{user.FullName} <{user.Email}> as {m.Role}");
        Toast($"Account created for {user.FullName}. They will be asked to change the password at first sign-in.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();
        var roles = await _users.GetRolesAsync(user);
        var profile = await _db.Technicians.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id);
        return View("Form", await WithCategoriesAsync(new UserFormViewModel
        {
            Id = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? "",
            Role = roles.FirstOrDefault() ?? Roles.Employee,
            IsSelf = user.Id == Me.Id,
            SpecializationId = profile?.SpecializationId,
            ContactNumber = profile?.ContactNumber,
            Availability = profile?.Availability ?? Availability.Available
        }));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(UserFormViewModel m)
    {
        var user = await _users.FindByIdAsync(m.Id ?? "");
        if (user is null) return NotFound();
        m.IsSelf = user.Id == Me.Id;
        ModelState.Remove(nameof(m.Password));
        if (!Roles.All.Contains(m.Role)) ModelState.AddModelError(nameof(m.Role), "Choose a role.");
        await ValidateTechnicianAsync(m);
        if (!ModelState.IsValid) return View("Form", await WithCategoriesAsync(m));

        var changes = new List<string>();
        var email = m.Email.Trim();
        if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            var other = await _users.FindByEmailAsync(email);
            if (other is not null && other.Id != user.Id)
            {
                ModelState.AddModelError(nameof(m.Email), "Another account already uses this email.");
                return View("Form", await WithCategoriesAsync(m));
            }
            user.Email = email;
            user.UserName = email;
            changes.Add($"email → {email}");
        }
        if (user.FullName != m.FullName.Trim())
        {
            user.FullName = m.FullName.Trim();
            changes.Add($"name → {user.FullName}");
        }

        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors.DistinctBy(AccountController.Friendly))
                ModelState.AddModelError("", AccountController.Friendly(e));
            return View("Form", await WithCategoriesAsync(m));
        }

        // USR-2 / BR-9: role change. Administrators can't change their own role (keeps at least one admin).
        var current = (await _users.GetRolesAsync(user)).FirstOrDefault() ?? Roles.Employee;
        if (current != m.Role)
        {
            if (m.IsSelf)
            {
                ModelState.AddModelError(nameof(m.Role), "You can't change your own role.");
                m.Role = current;
                return View("Form", await WithCategoriesAsync(m));
            }
            await _users.RemoveFromRolesAsync(user, await _users.GetRolesAsync(user));
            await _users.AddToRoleAsync(user, m.Role);
            await _users.UpdateSecurityStampAsync(user); // new menus apply at their next request
            changes.Add($"role {current} → {m.Role}");

            if (current == Roles.Technician) await ReturnTicketsToQueueAsync(user);
        }

        if (await SyncTechnicianAsync(user, m)) changes.Add("IT personnel details");

        // An administrator editing their own name or email sees it in the header straight away.
        if (m.IsSelf && changes.Count > 0) await _signIn.RefreshSignInAsync(user);

        await _audit.LogAsync("UserUpdated", $"{user.FullName}: " + (changes.Count == 0 ? "no changes" : string.Join(", ", changes)));
        Toast(changes.Count == 0 ? "No changes to save." : $"Saved changes to {user.FullName}.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>USR-1 / USR-6: deactivate or reactivate. Deactivated users can't sign in.</summary>
    [HttpPost]
    public async Task<IActionResult> ToggleActive(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == Me.Id)
        {
            Toast("You can't deactivate your own account.", "error");
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = !user.IsActive;
        await _users.UpdateAsync(user);
        var message = $"{user.FullName} has been {(user.IsActive ? "reactivated" : "deactivated")}.";
        if (!user.IsActive)
        {
            await _users.UpdateSecurityStampAsync(user); // signs them out within a minute
            var returned = await ReturnTicketsToQueueAsync(user);
            if (returned > 0) message += $" {returned} open ticket(s) went back to the unassigned queue.";
        }
        await _audit.LogAsync(user.IsActive ? "UserReactivated" : "UserDeactivated", user.FullName);
        Toast(message);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>USR-3: the administrator resets a password; the user must change it at next sign-in.</summary>
    [HttpPost]
    public async Task<IActionResult> ResetPassword(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();

        var temp = TemporaryPassword();
        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var result = await _users.ResetPasswordAsync(user, token, temp);
        if (!result.Succeeded)
        {
            Toast("The password could not be reset. Please try again.", "error");
            return RedirectToAction(nameof(Index));
        }
        user.MustChangePassword = true;
        await _users.UpdateAsync(user);
        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await _audit.LogAsync("PasswordReset", $"Password reset for {user.FullName} by administrator.");

        TempData["TempPasswordFor"] = user.FullName;
        TempData["TempPassword"] = temp;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>USR-4 / USR-5 / BR-8: delete only accounts with no ticket history.</summary>
    [HttpPost]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await _users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == Me.Id)
        {
            Toast("You can't delete your own account.", "error");
            return RedirectToAction(nameof(Index));
        }

        var hasHistory = await _db.Tickets.AnyAsync(t => t.RequesterId == id || t.AssignedTechnicianId == id)
                         || await _db.TicketComments.AnyAsync(c => c.AuthorId == id)
                         || await _db.TicketActivities.AnyAsync(a => a.ActorId == id);
        if (hasHistory)
        {
            Toast($"{user.FullName} has ticket history and can't be deleted. Deactivate the account instead.", "warning");
            return RedirectToAction(nameof(Index));
        }

        var name = user.FullName;
        // Remove rows that belong only to this account. (MySQL would cascade these through the
        // foreign keys, but doing it here keeps every database provider consistent.)
        _db.Technicians.RemoveRange(await _db.Technicians.Where(t => t.UserId == id).ToListAsync());
        _db.Notifications.RemoveRange(await _db.Notifications.Where(n => n.UserId == id).ToListAsync());
        await _db.SaveChangesAsync();
        await _users.DeleteAsync(user);
        await _audit.LogAsync("UserDeleted", $"{name} <{user.Email}>");
        Toast($"{name}'s account was deleted.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Keeps the Technicians table in step with the role: technicians get a record with their
    /// work details, and the record is removed when someone stops being a technician.
    /// Returns true when the technician details changed.
    /// </summary>
    private async Task<bool> SyncTechnicianAsync(ApplicationUser user, UserFormViewModel m)
    {
        var profile = await _db.Technicians.FirstOrDefaultAsync(p => p.UserId == user.Id);
        if (m.Role != Roles.Technician)
        {
            if (profile is null) return false;
            _db.Technicians.Remove(profile);
            await _db.SaveChangesAsync();
            return false;
        }

        var phone = string.IsNullOrWhiteSpace(m.ContactNumber) ? null : m.ContactNumber.Trim();
        if (profile is null)
        {
            profile = new Technician { UserId = user.Id };
            _db.Technicians.Add(profile);
        }
        else if (profile.SpecializationId == m.SpecializationId && profile.ContactNumber == phone && profile.Availability == m.Availability)
        {
            return false;
        }
        profile.SpecializationId = m.SpecializationId;
        profile.ContactNumber = phone;
        profile.Availability = m.Availability;
        await _db.SaveChangesAsync();
        return true;
    }

    private async Task ValidateTechnicianAsync(UserFormViewModel m)
    {
        if (m.Role != Roles.Technician)
        {
            // Technician fields are ignored for other roles.
            ModelState.Remove(nameof(m.ContactNumber));
            return;
        }
        if (!Enum.IsDefined(m.Availability))
            ModelState.AddModelError(nameof(m.Availability), "Choose an availability.");
        if (m.SpecializationId.HasValue && !await _db.Categories.AnyAsync(c => c.Id == m.SpecializationId))
            ModelState.AddModelError(nameof(m.SpecializationId), "Choose a valid specialization.");
    }

    private async Task<UserFormViewModel> WithCategoriesAsync(UserFormViewModel m)
    {
        m.Categories = await _db.Categories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(c.Name, c.Id.ToString()))
            .ToListAsync();
        return m;
    }

    private async Task<int> ReturnTicketsToQueueAsync(ApplicationUser tech)
    {
        var tickets = await _db.Tickets
            .Where(t => t.AssignedTechnicianId == tech.Id && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed)
            .ToListAsync();
        foreach (var t in tickets)
        {
            t.AssignedTechnicianId = null;
            t.UpdatedAt = DateTime.UtcNow;
            t.Version = Guid.NewGuid();
            _db.TicketActivities.Add(new TicketActivity
            {
                TicketId = t.Id, ActorId = Me.Id, Action = ActivityTypes.Unassigned, OldValue = tech.FullName, CreatedAt = DateTime.UtcNow
            });
            _notify.Notify(t.RequesterId, t.Id, $"Your ticket {Ui.TicketNo(t.Id)} is waiting for a new technician.");
        }
        await _db.SaveChangesAsync();
        return tickets.Count;
    }

    private async Task<Dictionary<string, string>> RoleMapAsync()
    {
        var pairs = await (from ur in _db.UserRoles
                           join r in _db.Roles on ur.RoleId equals r.Id
                           select new { ur.UserId, r.Name }).ToListAsync();
        // One role per user; if several, show the highest.
        return pairs.GroupBy(p => p.UserId).ToDictionary(
            g => g.Key,
            g => g.Select(p => p.Name ?? Roles.Employee).OrderByDescending(n => Array.IndexOf(Roles.All, n)).First());
    }

    private static string TemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnpqrstuvwxyz";
        var chars = new char[10];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        for (var i = 1; i < 5; i++) chars[i] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        for (var i = 5; i < 10; i++) chars[i] = (char)('0' + RandomNumberGenerator.GetInt32(10));
        return new string(chars);
    }
}
