using Microsoft.AspNetCore.Identity;

namespace EsyaTicketing.Models;

public enum UserType { Client = 1, Esyasoft = 2 }

public enum TicketStatus
{
    New, Acknowledged, InProgress, WaitingForClient, OnHold,
    Resolved, Closed, Reopened, Rejected, Duplicate, Cancelled
}

public enum Priority { P1 = 1, P2 = 2, P3 = 3, P4 = 4 }
public enum Severity { Critical = 1, High = 2, Medium = 3, Low = 4 }

/// <summary>Bug / Issue / NewDevelopment / ChangeRequest are the four headline categories on the dashboard.</summary>
public enum TicketType
{
    Bug, Issue, NewDevelopment, ChangeRequest,
    ServiceRequest, Query, DataIssue, SecurityFinding
}

public enum TicketEnvironment { Production, UAT, Staging, Training }
public enum RootCause { CodeDefect, Configuration, DataIssue, Infrastructure, ThirdParty, UserError, Design, Unknown }
public enum ResolutionType { CodeFix, ConfigChange, DataFix, Workaround, TrainingQuery, NoFaultFound, DeliveredAsRequested }

public static class Roles
{
    public const string ClientUser = "ClientUser";
    public const string ClientAdmin = "ClientAdmin";
    public const string SupportEngineer = "SupportEngineer";
    public const string ProductOwner = "ProductOwner";
    public const string EsyAdmin = "EsyAdmin";

    public static readonly string[] All = { ClientUser, ClientAdmin, SupportEngineer, ProductOwner, EsyAdmin };
    public static readonly string[] ClientRoles = { ClientUser, ClientAdmin };
    public static readonly string[] EsyRoles = { SupportEngineer, ProductOwner, EsyAdmin };
}

public static class Policies
{
    public const string Esyasoft = "EsyasoftSide";
    public const string EsyAdmin = "EsyAdminOnly";
    public const string CanCloseTickets = "CanCloseTickets";
    public const string ManageUsers = "ManageUsers";
}

public static class AppClaims
{
    public const string FullName = "esya:full_name";
    public const string UserType = "esya:user_type";
    public const string ClientId = "esya:client_id";
    public const string Vapt = "esya:vapt";
    public const string MustChangePassword = "esya:must_change_pw";
}

public static class ProductCodes
{
    public const string Vapt = "VAPT";
}

public class ApplicationUser : IdentityUser<int>
{
    public string FullName { get; set; } = "";
    public string? Designation { get; set; }
    public UserType UserType { get; set; }
    public int? ClientId { get; set; }
    public Client? Client { get; set; }
    public bool IsActive { get; set; } = true;
    public bool CanAccessVapt { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Client
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string? ContactEmail { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<ApplicationUser> Users { get; set; } = new();
}

public class Product
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ProductModule> Modules { get; set; } = new();
}

public class ProductModule
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public string Name { get; set; } = "";
}

public class SlaPolicy
{
    public int Id { get; set; }
    public Priority Priority { get; set; }
    public int FirstResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
}

public class Ticket
{
    public int Id { get; set; }
    public string TicketNumber { get; set; } = "";

    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int? ModuleId { get; set; }
    public ProductModule? Module { get; set; }

    public TicketEnvironment Environment { get; set; }
    public TicketType Type { get; set; }
    public string Summary { get; set; } = "";
    public string Description { get; set; } = "";
    public string? StepsToReproduce { get; set; }
    public string? ExpectedResult { get; set; }
    public string? ActualResult { get; set; }

    public Severity Severity { get; set; }
    public Priority Priority { get; set; }
    public string? AffectedScope { get; set; }
    public DateTime? OccurredAt { get; set; }
    public string? ProductVersion { get; set; }
    public string? ExternalRef { get; set; }
    public string? ExtraFieldsJson { get; set; }
    public bool IsRestricted { get; set; }

    public int ReporterId { get; set; }
    public ApplicationUser Reporter { get; set; } = null!;
    public string? ReporterPhone { get; set; }
    public string? CcEmails { get; set; }

    public TicketStatus Status { get; set; } = TicketStatus.New;
    public int? AssigneeId { get; set; }
    public ApplicationUser? Assignee { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? FirstResponseAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int ReopenCount { get; set; }

    public string? ResolutionSummary { get; set; }
    public RootCause? RootCause { get; set; }
    public ResolutionType? ResolutionType { get; set; }
    public string? FixedInVersion { get; set; }
    public string? ParentTicketNumber { get; set; }

    // Expected closure date (ECD): proposed from the SLA at creation, revisable by Esyasoft with a logged reason.
    public DateTime? ExpectedClosureDate { get; set; }
    public DateTime? OriginalExpectedClosureDate { get; set; }
    public int EcdChangeCount { get; set; }
    public List<ExpectedDateChange> ExpectedDateChanges { get; set; } = new();

    // SLA bookkeeping (see Sla.cs)
    public DateTime SlaStartAt { get; set; }
    public int SlaFirstResponseMinutes { get; set; }
    public int SlaResolutionMinutes { get; set; }
    public DateTime FirstResponseDue { get; set; }
    public DateTime ResolutionDue { get; set; }
    public DateTime SlaAtRiskAt { get; set; }
    public DateTime? PausedAt { get; set; }
    public long PausedSeconds { get; set; }

    public int? CsatRating { get; set; }
    public string? CsatComment { get; set; }

    public List<TicketComment> Comments { get; set; } = new();
    public List<TicketEvent> Events { get; set; } = new();
    public List<TicketAttachment> Attachments { get; set; } = new();
}

public class TicketComment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int AuthorId { get; set; }
    public ApplicationUser Author { get; set; } = null!;
    public string Body { get; set; } = "";
    public bool IsInternal { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<TicketAttachment> Attachments { get; set; } = new();
}

public class TicketAttachment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int? CommentId { get; set; }
    public TicketComment? Comment { get; set; }
    public string FileName { get; set; } = "";
    public string StoredName { get; set; } = "";
    public long SizeBytes { get; set; }
    public int UploadedById { get; set; }
    public DateTime UploadedAt { get; set; }
}

/// <summary>Immutable per-ticket history entries (status, assignment, priority changes...).</summary>
public class TicketEvent
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public int? ActorId { get; set; }
    public ApplicationUser? Actor { get; set; }
    public string EventType { get; set; } = "";
    public string Detail { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>One revision of a ticket's expected closure date. Rows are never edited or deleted.</summary>
public class ExpectedDateChange
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;
    public DateTime? PreviousDate { get; set; }
    public DateTime NewDate { get; set; }
    /// <summary>Calendar days moved (positive = pushed out / slipped, negative = pulled in).</summary>
    public int DaysShift { get; set; }
    public string Reason { get; set; } = "";
    public int ChangedById { get; set; }
    public ApplicationUser ChangedBy { get; set; } = null!;
    public DateTime ChangedAt { get; set; }
}

/// <summary>Append-only platform audit trail.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Detail { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}
