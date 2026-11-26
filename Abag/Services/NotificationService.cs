using Abag.Data;
using Abag.Models;
using Microsoft.EntityFrameworkCore;

namespace Abag.Services;

public class NotificationService
{
    private readonly AbagDbContext _db;

    public NotificationService(AbagDbContext db) => _db = db;

    /// <summary>Queues an in-app notification; saved with the caller's next SaveChanges.</summary>
    public void Notify(string? userId, int? ticketId, string message)
    {
        if (string.IsNullOrEmpty(userId)) return;
        _db.Notifications.Add(new Notification
        {
            UserId = userId, TicketId = ticketId, Message = message, CreatedAt = DateTime.UtcNow
        });
    }

    public Task<int> UnreadCountAsync(string userId) =>
        _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead);

    public Task<List<Notification>> LatestAsync(string userId, int take) =>
        _db.Notifications.AsNoTracking().Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).Take(take).ToListAsync();
}
