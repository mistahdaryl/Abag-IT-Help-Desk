using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Abag.Models.ViewModels;

public class UserRow
{
    public string Id { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Role { get; set; } = "";
    public bool IsActive { get; set; }
    public bool IsLockedOut { get; set; }
    public bool MustChangePassword { get; set; }
    public int TicketCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Specialization { get; set; }
    public Availability? Availability { get; set; }
}

public class UserListViewModel
{
    public List<UserRow> Items { get; set; } = new();
    public string? Q { get; set; }
    public string? Role { get; set; }
    public string? Status { get; set; }
    public int Page { get; set; } = 1;
    public int TotalPages { get; set; } = 1;
    public int TotalCount { get; set; }
    public string CurrentUserId { get; set; } = "";
}

public class UserFormViewModel
{
    public string? Id { get; set; }

    [Required(ErrorMessage = "Enter the full name.")]
    [StringLength(100, ErrorMessage = "Keep the name under 100 characters.")]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Enter an email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Choose a role.")]
    public string Role { get; set; } = Roles.Employee;

    [DataType(DataType.Password)]
    [Display(Name = "Temporary password")]
    public string? Password { get; set; }

    // IT personnel details (Technicians table), used only when Role is Technician.
    [Display(Name = "Specialization")]
    public int? SpecializationId { get; set; }

    [Phone(ErrorMessage = "Enter a valid phone number.")]
    [StringLength(30, ErrorMessage = "Keep the contact number under 30 characters.")]
    [Display(Name = "Contact number")]
    public string? ContactNumber { get; set; }

    public Availability Availability { get; set; } = Availability.Available;

    [ValidateNever]
    public List<SelectListItem> Categories { get; set; } = new();

    public bool IsSelf { get; set; }
    public bool IsEdit => !string.IsNullOrEmpty(Id);
}

public class CategoryFormViewModel
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Enter a category name.")]
    [StringLength(50, ErrorMessage = "Keep the name under 50 characters.")]
    public string Name { get; set; } = "";

    [StringLength(250, ErrorMessage = "Keep the description under 250 characters.")]
    public string? Description { get; set; }
}

public class CategoryRow
{
    public Category Category { get; set; } = null!;
    public int TicketCount { get; set; }
    public int OpenCount { get; set; }
}

public class CategoryListViewModel
{
    public List<CategoryRow> Items { get; set; } = new();
    public CategoryFormViewModel Form { get; set; } = new();
}

public class AuditListViewModel
{
    public List<AuditLog> Items { get; set; } = new();
    public string? Q { get; set; }
    public int Page { get; set; } = 1;
    public int TotalPages { get; set; } = 1;
    public int TotalCount { get; set; }
}
