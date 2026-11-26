using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace Abag.Models;

public class ApplicationUser : IdentityUser
{
    [Required, StringLength(100)]
    public string FullName { get; set; } = "";

    public bool IsActive { get; set; } = true;

    /// <summary>Set when an administrator resets the password; forces a change at next login.</summary>
    public bool MustChangePassword { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
