using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

/// <summary>Analytics and Reporting (SRS 4.9). RPT-5: administrators only.</summary>
[Authorize(Roles = Roles.Administrator)]
public class AnalyticsController : AbagController
{
    private readonly AbagDbContext _db;
    private readonly TicketService _tickets;

    public AnalyticsController(AbagDbContext db, TicketService tickets)
    {
        _db = db;
        _tickets = tickets;
    }

    public async Task<IActionResult> Index(int days = 30)
    {
        if (days is not (7 or 30 or 90 or 365)) days = 30;
        var now = DateTime.UtcNow;
        var from = DateTime.Today.AddDays(-(days - 1));
        var fromUtc = from.ToUniversalTime();

        var rows = await _db.Tickets.AsNoTracking()
            .Select(t => new { t.Status, t.Priority, t.CategoryId, t.CreatedAt, t.ResolvedAt, t.FirstResponseAt })
            .ToListAsync();
        var categories = await _db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);

        var created = rows.Where(r => r.CreatedAt >= fromUtc).ToList();
        var resolved = rows.Where(r => r.ResolvedAt >= fromUtc).ToList();

        var vm = new AnalyticsViewModel
        {
            Days = days,
            Created = created.Count,
            Resolved = resolved.Count,
            OpenNow = rows.Count(r => r.Status != TicketStatus.Resolved && r.Status != TicketStatus.Closed),
            AvgResolutionHours = resolved.Count == 0 ? null : resolved.Average(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalHours)
        };

        // BR-10 monitoring: share of tickets in the period answered within the target time.
        var measurable = created.Where(r => r.FirstResponseAt != null || now > TicketRules.ResponseDue(r.CreatedAt, r.Priority)).ToList();
        if (measurable.Count > 0)
            vm.ResponseMetPercent = (int)Math.Round(100.0 * measurable.Count(r =>
                r.FirstResponseAt != null && r.FirstResponseAt <= TicketRules.ResponseDue(r.CreatedAt, r.Priority)) / measurable.Count);

        // RPT-1: volume over time (daily up to 90 days, weekly for a year)
        var step = days > 90 ? 7 : 1;
        for (var d = from; d <= DateTime.Today; d = d.AddDays(step))
        {
            var start = d;
            var end = d.AddDays(step);
            vm.Daily.Add(new DayBar(d,
                created.Count(r => r.CreatedAt.ToLocalTime() >= start && r.CreatedAt.ToLocalTime() < end),
                resolved.Count(r => r.ResolvedAt!.Value.ToLocalTime() >= start && r.ResolvedAt.Value.ToLocalTime() < end)));
        }

        // RPT-2: priority mix and category breakdown (tickets created in the period)
        foreach (var p in Enum.GetValues<TicketPriority>()) vm.PriorityMix[p] = created.Count(r => r.Priority == p);
        vm.Categories = created.GroupBy(r => r.CategoryId)
            .Select(g => new NameCount(categories.GetValueOrDefault(g.Key, "Unknown"), g.Count()))
            .OrderByDescending(x => x.Count).ToList();

        // RPT-3: resolution time by priority
        vm.ResolutionByPriority = Enum.GetValues<TicketPriority>().OrderByDescending(p => p)
            .Select(p =>
            {
                var set = resolved.Where(r => r.Priority == p).ToList();
                return (p, set.Count == 0 ? (double?)null : set.Average(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalHours), set.Count);
            }).ToList();

        // RPT-4: open tickets per technician
        vm.Workload = await _tickets.GetWorkloadAsync(fromUtc);

        return View(vm);
    }
}
