using System.ComponentModel.DataAnnotations;

namespace Abag.Models;

public class Ticket
{
    public int Id { get; set; }

    [Required, StringLength(150)]
    public string Title { get; set; } = "";

    [Required, StringLength(4000)]
    public string Description { get; set; } = "";

    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    public TicketPriority Priority { get; set; } = TicketPriority.Medium;
    public TicketStatus Status { get; set; } = TicketStatus.Open;

    [Required]
    public string RequesterId { get; set; } = "";
    public ApplicationUser? Requester { get; set; }

    public string? AssignedTechnicianId { get; set; }
    public ApplicationUser? AssignedTechnician { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    /// <summary>How the problem was fixed. Required when a ticket is marked Resolved (resolution record).</summary>
    [StringLength(2000)]
    public string? ResolutionSummary { get; set; }

    /// <summary>First time IT responded (public reply or status change). Used for BR-10 monitoring.</summary>
    public DateTime? FirstResponseAt { get; set; }

    /// <summary>Concurrency token: changes on every update so two people can't silently overwrite each other.</summary>
    public Guid Version { get; set; } = Guid.NewGuid();

    public ICollection<TicketComment> Comments { get; set; } = new List<TicketComment>();
    public ICollection<TicketActivity> Activities { get; set; } = new List<TicketActivity>();

    public bool IsActive => Status != TicketStatus.Resolved && Status != TicketStatus.Closed;
}

public class TicketComment
{
    public int Id { get; set; }

    public int TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    [Required]
    public string AuthorId { get; set; } = "";
    public ApplicationUser? Author { get; set; }

    [Required, StringLength(4000)]
    public string Body { get; set; } = "";

    /// <summary>Internal notes are visible to technicians and administrators only.</summary>
    public bool IsInternal { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class TicketActivity
{
    public int Id { get; set; }

    public int TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    [Required]
    public string ActorId { get; set; } = "";
    public ApplicationUser? Actor { get; set; }

    [Required, StringLength(40)]
    public string Action { get; set; } = "";

    [StringLength(200)]
    public string? OldValue { get; set; }

    [StringLength(200)]
    public string? NewValue { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Notification
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public int? TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    [Required, StringLength(300)]
    public string Message { get; set; } = "";

    public bool IsRead { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public int Id { get; set; }

    public string? UserId { get; set; }

    [StringLength(256)]
    public string? UserName { get; set; }

    [Required, StringLength(60)]
    public string Action { get; set; } = "";

    [StringLength(500)]
    public string? Details { get; set; }

    [StringLength(64)]
    public string? IpAddress { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
