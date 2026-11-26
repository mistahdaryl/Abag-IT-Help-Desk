using System.Security.Claims;
using Abag.Models;

namespace Abag.Infrastructure;

/// <summary>The signed-in user performing an action, read from the auth cookie.</summary>
public record Actor(string Id, string Name, string Email, bool IsAdmin, bool IsTechnician)
{
    public bool IsStaff => IsAdmin || IsTechnician;

    public string Role => IsAdmin ? Roles.Administrator : IsTechnician ? Roles.Technician : Roles.Employee;

    public static Actor From(ClaimsPrincipal user) => new(
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        user.FindFirstValue(AbagClaims.FullName) ?? user.Identity?.Name ?? "",
        user.Identity?.Name ?? "",
        user.IsInRole(Roles.Administrator),
        user.IsInRole(Roles.Technician));
}

/// <summary>Outcome of a business operation, shown to the user as a message.</summary>
public record OpResult(bool Ok, string Message, int StatusCode = 200)
{
    public static OpResult Success(string message) => new(true, message);
    public static OpResult Fail(string message, int statusCode = 400) => new(false, message, statusCode);
    public static OpResult Forbidden(string message = "You don't have permission to do that.") => new(false, message, 403);
    public static OpResult NotFound(string message = "That ticket no longer exists.") => new(false, message, 404);
    public static OpResult Conflict() => new(false, "Someone else changed this ticket a moment ago. The page has been refreshed, please try again.", 409);
}
