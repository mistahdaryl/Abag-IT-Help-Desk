using Abag.Data;
using Abag.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

/// <summary>In-app notifications (SRS 4.10).</summary>
public class NotificationsController : AbagController
{
    private const int PageSize = 15;
    private readonly AbagDbContext _db;

    public NotificationsController(AbagDbContext db) => _db = db;

    public async Task<IActionResult> Index(bool unread = false, int page = 1)
    {
        var me = Me;
        var q = _db.Notifications.AsNoTracking().Where(n => n.UserId == me.Id);
        if (unread) q = q.Where(n => !n.IsRead);
        var total = await q.CountAsync();
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, pages);

        ViewData["Unread"] = unread;
        ViewData["Page"] = page;
        ViewData["TotalPages"] = pages;
        ViewData["UnreadCount"] = await _db.Notifications.CountAsync(n => n.UserId == me.Id && !n.IsRead);
        var items = await q.OrderByDescending(n => n.CreatedAt).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        return View(items);
    }

    /// <summary>Opens the related ticket and marks the notification as read.</summary>
    public async Task<IActionResult> Open(int id)
    {
        var me = Me;
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id);
        if (n is null) return NotFound();
        if (!n.IsRead)
        {
            n.IsRead = true;
            await _db.SaveChangesAsync();
        }
        return n.TicketId.HasValue
            ? RedirectToAction("Details", "Tickets", new { id = n.TicketId })
            : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> MarkRead(int id)
    {
        var me = Me;
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id);
        if (n is null) return Result(OpResult.NotFound("That notification no longer exists."));
        n.IsRead = true;
        await _db.SaveChangesAsync();
        return Result(OpResult.Success("Marked as read."));
    }

    [HttpPost]
    public async Task<IActionResult> MarkAllRead()
    {
        var me = Me;
        var unread = await _db.Notifications.Where(n => n.UserId == me.Id && !n.IsRead).ToListAsync();
        unread.ForEach(n => n.IsRead = true);
        await _db.SaveChangesAsync();
        return Result(OpResult.Success(unread.Count == 0 ? "You're all caught up." : $"Marked {unread.Count} notification(s) as read."));
    }
}
