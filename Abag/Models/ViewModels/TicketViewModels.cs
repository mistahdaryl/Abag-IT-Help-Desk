using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Abag.Models.ViewModels;

public class TicketCreateViewModel
{
    [Required(ErrorMessage = "Give your problem a short subject.")]
    [StringLength(150, ErrorMessage = "Keep the subject under 150 characters.")]
    [Display(Name = "Subject")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Choose the category that fits best.")]
    [Display(Name = "Category")]
    public int? CategoryId { get; set; }

    [Required(ErrorMessage = "Choose how urgent this is.")]
    [Display(Name = "Priority")]
    public TicketPriority? Priority { get; set; }

    [Required(ErrorMessage = "Describe what's going on.")]
    [StringLength(4000, ErrorMessage = "Keep the description under 4,000 characters.")]
    [Display(Name = "What's going on?")]
    public string Description { get; set; } = "";

    [ValidateNever]
    public List<SelectListItem> Categories { get; set; } = new();
}

public class TicketFilter
{
    public string? Q { get; set; }
    /// <summary>"active", "all", or a TicketStatus name. Null = role default.</summary>
    public string? Status { get; set; }
    public TicketPriority? Priority { get; set; }
    public int? CategoryId { get; set; }
    /// <summary>"me", "none", or a technician user id (staff only).</summary>
    public string? Tech { get; set; }
    public string? Sort { get; set; }
    public int Page { get; set; } = 1;
}

public class TicketRow
{
    public Ticket Ticket { get; set; } = null!;
    public bool ResponseOverdue { get; set; }
    public DateTime ResponseDue { get; set; }
}

public class TicketListViewModel
{
    public string Mode { get; set; } = "employee"; // employee | technician | admin
    public TicketFilter Filter { get; set; } = new();
    public List<TicketRow> Items { get; set; } = new();
    public int Page { get; set; } = 1;
    public int TotalPages { get; set; } = 1;
    public int TotalCount { get; set; }
    public List<Category> Categories { get; set; } = new();
    public List<ApplicationUser> Technicians { get; set; } = new();

    // Technician queue summary
    public int AssignedToMe { get; set; }
    public int Unassigned { get; set; }
    public int Urgent { get; set; }

    public bool IsStaff => Mode != "employee";
    public bool HasFilters =>
        !string.IsNullOrWhiteSpace(Filter.Q) || Filter.Priority.HasValue || Filter.CategoryId.HasValue ||
        !string.IsNullOrEmpty(Filter.Tech) || (Filter.Status is not null && Filter.Status != DefaultStatus);
    public string DefaultStatus => IsStaff ? "active" : "all";
}

public class TimelineItem
{
    public TicketStatus? Stage { get; init; }

    public static TicketStatus? StageFor(TicketActivity activity)
    {
        if (activity.Action == ActivityTypes.Created) return TicketStatus.Open;
        if (activity.Action is not (ActivityTypes.StatusChanged or ActivityTypes.Reopened)) return null;
        return Enum.TryParse<TicketStatus>(activity.NewValue, out var stage) && Enum.IsDefined(stage)
            ? stage : null;
    }

    public DateTime When { get; set; }
    public string Kind { get; set; } = "event"; // reply | note | event
    public string ActorName { get; set; } = "";
    public bool ActorIsStaff { get; set; }
    public string Text { get; set; } = "";
    public string Icon { get; set; } = "dot";
}

public class TicketDetailsViewModel
{
    public Ticket Ticket { get; set; } = null!;
    public List<TimelineItem> Timeline { get; set; } = new();
    public bool IsStaff { get; set; }
    public bool IsAdmin { get; set; }
    public bool IsRequester { get; set; }
    public bool CanWork { get; set; }
    public bool CanClaim { get; set; }
    public bool CanAssign { get; set; }
    public bool CanReply { get; set; }
    public bool CanNote { get; set; }
    public bool CanReopen { get; set; }
    public bool CanConfirm { get; set; }
    public bool CanChangePriority { get; set; }
    public List<TicketStatus> AllowedStatuses { get; set; } = new();
    public List<TechnicianOption> Technicians { get; set; } = new();
    public DateTime ResponseDue { get; set; }
    public bool ResponseOverdue { get; set; }
}

public class ReplyInput
{
    [Required(ErrorMessage = "Type a message first.")]
    [StringLength(4000, ErrorMessage = "Keep the message under 4,000 characters.")]
    public string Body { get; set; } = "";
    public bool IsInternal { get; set; }
}

public class TechnicianOption
{
    public ApplicationUser User { get; set; } = null!;
    public Technician? Profile { get; set; }
    public int OpenTickets { get; set; }
}
