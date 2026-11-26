using System.ComponentModel.DataAnnotations;

namespace Abag.Models;

/// <summary>A message sent from the About/Contact page. Administrators read and delete these.</summary>
public class ContactMessage
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Enter your name.")]
    [StringLength(100, ErrorMessage = "Keep your name under 100 characters.")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(256)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Enter a subject.")]
    [StringLength(150, ErrorMessage = "Keep the subject under 150 characters.")]
    public string Subject { get; set; } = "";

    [Required(ErrorMessage = "Write your message.")]
    [StringLength(2000, ErrorMessage = "Keep the message under 2,000 characters.")]
    public string Message { get; set; } = "";

    public bool IsRead { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
