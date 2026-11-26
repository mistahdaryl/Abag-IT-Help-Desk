using System.Security.Claims;
using Abag.Data;
using Abag.Models;

namespace Abag.Services;

/// <summary>Security log (SRS 5.3 Auditing): ticket changes, account changes and failed logins.</summary>
public class AuditService
{
    private readonly AbagDbContext _db;
    private readonly IHttpContextAccessor _http;

    public AuditService(AbagDbContext db, IHttpContextAccessor http)
    {
        _db = db;
        _http = http;
    }

    /// <summary>Adds an entry; saved with the caller's next SaveChanges.</summary>
    public void Add(string action, string? details, string? userId = null, string? userName = null)
    {
        var ctx = _http.HttpContext;
        _db.AuditLogs.Add(new AuditLog
        {
            Action = action,
            Details = details is { Length: > 500 } ? details[..500] : details,
            UserId = userId ?? ctx?.User.FindFirstValue(ClaimTypes.NameIdentifier),
            UserName = userName ?? ctx?.User.Identity?.Name,
            IpAddress = ctx?.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = DateTime.UtcNow
        });
    }

    public async Task LogAsync(string action, string? details, string? userId = null, string? userName = null)
    {
        Add(action, details, userId, userName);
        await _db.SaveChangesAsync();
    }
}
