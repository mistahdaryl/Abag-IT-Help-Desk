using Abag.Data;
using Abag.Infrastructure;
using Abag.Models;
using Abag.Models.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Abag.Controllers;

public class ProfileController : AbagController
{
    private readonly AbagDbContext _db;
    private readonly UserManager<ApplicationUser> _users;

    public ProfileController(AbagDbContext db, UserManager<ApplicationUser> users)
    {
        _db = db;
        _users = users;
    }

    public async Task<IActionResult> Index()
    {
        var user = await _users.GetUserAsync(User);
        if (user is null) return RedirectToAction("Login", "Account");
        return View(new ProfileViewModel
        {
            FullName = user.FullName,
            Email = user.Email ?? "",
            Role = Me.Role,
            CreatedAt = user.CreatedAt,
            TicketsRequested = await _db.Tickets.CountAsync(t => t.RequesterId == user.Id),
            TicketsAssigned = await _db.Tickets.CountAsync(t => t.AssignedTechnicianId == user.Id)
        });
    }
}
