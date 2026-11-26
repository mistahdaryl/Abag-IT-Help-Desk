namespace Abag.Models;

public enum TicketStatus
{
    Open = 0,
    InProgress = 1,
    WaitingOnUser = 2,
    Resolved = 3,
    Closed = 4
}

public enum TicketPriority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public enum Availability
{
    Available = 0,
    Busy = 1,
    OnLeave = 2
}

public static class Roles
{
    public const string Administrator = "Administrator";
    public const string Technician = "Technician";
    public const string Employee = "Employee";

    /// <summary>For [Authorize(Roles = Roles.Staff)].</summary>
    public const string Staff = Administrator + "," + Technician;

    public static readonly string[] All = { Employee, Technician, Administrator };
}

public static class ActivityTypes
{
    public const string Created = "Created";
    public const string StatusChanged = "StatusChanged";
    public const string Assigned = "Assigned";
    public const string Claimed = "Claimed";
    public const string Reassigned = "Reassigned";
    public const string Unassigned = "Unassigned";
    public const string PriorityChanged = "PriorityChanged";
    public const string Reopened = "Reopened";
    public const string Replied = "Replied";
    public const string InternalNote = "InternalNote";
    public const string Resolved = "Resolved";
}

public static class AbagClaims
{
    public const string FullName = "abag:fullname";
    public const string MustChangePassword = "abag:mustchangepw";
}
