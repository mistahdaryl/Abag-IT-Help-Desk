using System.ComponentModel.DataAnnotations;

namespace Abag.Models;

/// <summary>
/// IT personnel record. Every user with the Technician role has one row here
/// (one-to-one with ApplicationUser) holding work details that only apply to technicians.
/// </summary>
public class Technician
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    /// <summary>Main area of expertise, used to suggest who should get a ticket.</summary>
    [Display(Name = "Specialization")]
    public int? SpecializationId { get; set; }
    public Category? Specialization { get; set; }

    [Phone(ErrorMessage = "Enter a valid phone number.")]
    [StringLength(30)]
    [Display(Name = "Contact number")]
    public string? ContactNumber { get; set; }

    public Availability Availability { get; set; } = Availability.Available;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
