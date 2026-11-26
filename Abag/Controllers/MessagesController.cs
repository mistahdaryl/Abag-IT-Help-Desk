using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

/// <summary>Messages sent from the Contact form. Administrators read, mark and delete them.</summary>
[Authorize(Roles = Roles.Administrator)]
public class MessagesController : AbagController
{
    private readonly AbagDbContext _db;
    private readonly AuditService _audit;

    public MessagesController(AbagDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IActionResult> Index(bool unread = false)
    {
        var q = _db.ContactMessages.AsNoTracking().AsQueryable();
        if (unread) q = q.Where(m => !m.IsRead);
        ViewData["Unread"] = unread;
        ViewData["UnreadCount"] = await _db.ContactMessages.CountAsync(m => !m.IsRead);
        return View(await q.OrderByDescending(m => m.CreatedAt).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> ToggleRead(int id)
    {
        var m = await _db.ContactMessages.FindAsync(id);
        if (m is null) return Result(OpResult.NotFound("That message no longer exists."));
        m.IsRead = !m.IsRead;
        await _db.SaveChangesAsync();
        return Result(OpResult.Success(m.IsRead ? "Marked as read." : "Marked as unread."));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var m = await _db.ContactMessages.FindAsync(id);
        if (m is null) return Result(OpResult.NotFound("That message no longer exists."));
        _db.ContactMessages.Remove(m);
        _audit.Add("ContactMessageDeleted", $"From {m.Name} <{m.Email}>: {m.Subject}");
        await _db.SaveChangesAsync();
        return Result(OpResult.Success("Message deleted."));
    }
}
