using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Abag.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

/// <summary>Category Management (SRS 4.8). Administrators only.</summary>
[Authorize(Roles = Roles.Administrator)]
public class CategoriesController : AbagController
{
    private readonly AbagDbContext _db;
    private readonly AuditService _audit;

    public CategoriesController(AbagDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    [HttpGet]
    public async Task<IActionResult> Index() => View(await BuildListAsync(new CategoryFormViewModel()));

    [HttpPost]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] CategoryFormViewModel m)
    {
        await ValidateUniqueAsync(m, "Form.");
        if (!ModelState.IsValid) return View("Index", await BuildListAsync(m));

        var c = new Category { Name = m.Name.Trim(), Description = Clean(m.Description) };
        _db.Categories.Add(c);
        _audit.Add("CategoryCreated", c.Name);
        await _db.SaveChangesAsync();
        Toast($"Category \"{c.Name}\" added.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var c = await _db.Categories.FindAsync(id);
        if (c is null) return NotFound();
        return View(new CategoryFormViewModel { Id = c.Id, Name = c.Name, Description = c.Description });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(CategoryFormViewModel m)
    {
        var c = await _db.Categories.FindAsync(m.Id);
        if (c is null) return NotFound();
        await ValidateUniqueAsync(m, "");
        if (!ModelState.IsValid) return View(m);

        var old = c.Name;
        c.Name = m.Name.Trim();
        c.Description = Clean(m.Description);
        _audit.Add("CategoryUpdated", old == c.Name ? c.Name : $"{old} → {c.Name}");
        await _db.SaveChangesAsync();
        Toast($"Category \"{c.Name}\" saved.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>CAT-1 / CAT-4: deactivating hides it from the New ticket form but keeps it on existing tickets.</summary>
    [HttpPost]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var c = await _db.Categories.FindAsync(id);
        if (c is null) return NotFound();
        c.IsActive = !c.IsActive;
        _audit.Add(c.IsActive ? "CategoryReactivated" : "CategoryDeactivated", c.Name);
        await _db.SaveChangesAsync();
        Toast(c.IsActive
            ? $"\"{c.Name}\" is active again and appears on the New ticket form."
            : $"\"{c.Name}\" deactivated. Existing tickets keep this category.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>CAT-3 / BR-8: categories used by tickets can't be deleted.</summary>
    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await _db.Categories.FindAsync(id);
        if (c is null) return NotFound();
        if (await _db.Tickets.AnyAsync(t => t.CategoryId == id))
        {
            Toast($"\"{c.Name}\" is used by tickets and can't be deleted. Deactivate it instead.", "warning");
            return RedirectToAction(nameof(Index));
        }
        // Technicians who specialised in this category keep their record without a specialization.
        foreach (var tech in await _db.Technicians.Where(t => t.SpecializationId == id).ToListAsync())
            tech.SpecializationId = null;
        _db.Categories.Remove(c);
        _audit.Add("CategoryDeleted", c.Name);
        await _db.SaveChangesAsync();
        Toast($"Category \"{c.Name}\" deleted.");
        return RedirectToAction(nameof(Index));
    }

    private async Task ValidateUniqueAsync(CategoryFormViewModel m, string prefix)
    {
        if (string.IsNullOrWhiteSpace(m.Name)) return;
        var name = m.Name.Trim().ToLower();
        if (await _db.Categories.AnyAsync(c => c.Name.ToLower() == name && c.Id != (m.Id ?? 0)))
            ModelState.AddModelError(prefix + nameof(m.Name), "A category with this name already exists."); // CAT-2
    }

    private async Task<CategoryListViewModel> BuildListAsync(CategoryFormViewModel form)
    {
        var cats = await _db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
        var usage = await _db.Tickets.AsNoTracking().Select(t => new { t.CategoryId, t.Status }).ToListAsync();
        return new CategoryListViewModel
        {
            Form = form,
            Items = cats.Select(c => new CategoryRow
            {
                Category = c,
                TicketCount = usage.Count(u => u.CategoryId == c.Id),
                OpenCount = usage.Count(u => u.CategoryId == c.Id && u.Status != TicketStatus.Resolved && u.Status != TicketStatus.Closed)
            }).ToList()
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
