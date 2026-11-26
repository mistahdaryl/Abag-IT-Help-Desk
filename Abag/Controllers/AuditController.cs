using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

/// <summary>SRS 5.3 Auditing and logging: only administrators can view these logs.</summary>
[Authorize(Roles = Roles.Administrator)]
public class AuditController : AbagController
{
    private const int PageSize = 20;
    private readonly AbagDbContext _db;

    public AuditController(AbagDbContext db) => _db = db;

    public async Task<IActionResult> Index(string? q, int page = 1)
    {
        var query = _db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(a => a.Action.ToLower().Contains(term)
                                     || (a.UserName != null && a.UserName.ToLower().Contains(term))
                                     || (a.Details != null && a.Details.ToLower().Contains(term)));
        }
        var vm = new AuditListViewModel { Q = q };
        vm.TotalCount = await query.CountAsync();
        vm.TotalPages = Math.Max(1, (int)Math.Ceiling(vm.TotalCount / (double)PageSize));
        vm.Page = Math.Clamp(page, 1, vm.TotalPages);
        vm.Items = await query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Skip((vm.Page - 1) * PageSize).Take(PageSize).ToListAsync();

        if (IsAjax) return PartialView("_AuditList", vm);
        return View(vm);
    }
}
