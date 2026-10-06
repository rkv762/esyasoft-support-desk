using System.ComponentModel.DataAnnotations;
using EsyaTicketing.Models;
using EsyaTicketing.Services;

namespace EsyaTicketing.ViewModels;

// ------------------------------------------------------------ account
public class LoginVm
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

public class ChangePasswordVm
{
    [Required, DataType(DataType.Password)] public string CurrentPassword { get; set; } = "";
    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 12)] public string NewPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = "";
}

// ------------------------------------------------------------ tickets
public class CreateTicketVm
{
    public int? ClientId { get; set; }
    [Required(ErrorMessage = "Select a product")] public int? ProductId { get; set; }
    public int? ModuleId { get; set; }
    public TicketEnvironment Environment { get; set; } = TicketEnvironment.Production;
    public TicketType Type { get; set; } = TicketType.Bug;
    public Priority Priority { get; set; } = Priority.P3;
    [Required, StringLength(150, MinimumLength = 8)] public string Summary { get; set; } = "";
    [Required, StringLength(8000, MinimumLength = 20, ErrorMessage = "Please describe the issue in at least 20 characters.")]
    public string Description { get; set; } = "";
    [StringLength(4000)] public string? StepsToReproduce { get; set; }
    [StringLength(2000)] public string? ExpectedResult { get; set; }
    [StringLength(2000)] public string? ActualResult { get; set; }
    [StringLength(200)] public string? AffectedScope { get; set; }
    public DateTime? OccurredAt { get; set; }
    [StringLength(50)] public string? ProductVersion { get; set; }
    [StringLength(80)] public string? ExternalRef { get; set; }
    [StringLength(30)] public string? ReporterPhone { get; set; }
    [StringLength(500)] public string? CcEmails { get; set; }
}

public class StatusChangeVm
{
    public TicketStatus NewStatus { get; set; }
    [StringLength(4000)] public string? Remark { get; set; }
    public bool RemarkInternal { get; set; }
    [StringLength(4000)] public string? ResolutionSummary { get; set; }
    public RootCause? RootCause { get; set; }
    public ResolutionType? ResolutionType { get; set; }
    [StringLength(50)] public string? FixedInVersion { get; set; }
    [StringLength(60)] public string? ParentTicketNumber { get; set; }
}

public class TicketListQuery
{
    public string? Q { get; set; }
    public string? View { get; set; }
    public TicketStatus? Status { get; set; }
    public Priority? Priority { get; set; }
    public TicketType? Type { get; set; }
    public int? ProductId { get; set; }
    public int? ClientId { get; set; }
    public string? Assignee { get; set; }
    public int? AgeMin { get; set; }
    public int? AgeMax { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Sort { get; set; }
    public int Page { get; set; } = 1;
}

public class Pager<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int Total { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

public class TicketListVm
{
    public Pager<Ticket> Result { get; set; } = new();
    public TicketListQuery Query { get; set; } = new();
    public List<Product> Products { get; set; } = new();
    public List<Client> Clients { get; set; } = new();
    public List<ApplicationUser> Engineers { get; set; } = new();
    public string Heading { get; set; } = "All Tickets";

    public Dictionary<string, string> RouteFor(int page)
    {
        var d = new Dictionary<string, string>();
        void Add(string k, object? v) { if (v is not null && v.ToString() is { Length: > 0 } s) d[k] = s; }
        Add("q", Query.Q); Add("view", Query.View); Add("status", Query.Status); Add("priority", Query.Priority);
        Add("type", Query.Type); Add("productId", Query.ProductId); Add("clientId", Query.ClientId);
        Add("assignee", Query.Assignee); Add("ageMin", Query.AgeMin); Add("ageMax", Query.AgeMax);
        Add("from", Query.From?.ToString("yyyy-MM-dd")); Add("to", Query.To?.ToString("yyyy-MM-dd"));
        Add("sort", Query.Sort); Add("page", page);
        return d;
    }
}

public record TimelineItem(DateTime When, string Kind, string Who, bool WhoIsEsyasoft, string Text, bool Internal, List<TicketAttachment> Files);

public class TicketDetailsVm
{
    public Ticket Ticket { get; set; } = null!;
    public List<TimelineItem> Timeline { get; set; } = new();
    public List<TicketAttachment> Attachments { get; set; } = new();
    public List<(string Label, string Value)> Extra { get; set; } = new();
    public List<TicketStatus> NextStatuses { get; set; } = new();
    public List<ApplicationUser> Engineers { get; set; } = new();
    public SlaState Sla { get; set; }
    public List<ExpectedDateChange> EcdChanges { get; set; } = new();
    public bool CanChangeEcd { get; set; }
    public bool CanComment { get; set; }
    public bool CanConfirm { get; set; }
    public bool CanReopen { get; set; }
    public bool CanCancel { get; set; }
}

public class CreateTicketPageVm
{
    public CreateTicketVm Form { get; set; } = new();
    public List<Product> Products { get; set; } = new();
    public List<Client> Clients { get; set; } = new();
    public Dictionary<string, string> Extra { get; set; } = new();
}

// ------------------------------------------------------------ dashboard
public class DashboardFilter
{
    public int? ClientId { get; set; }
    public int? ProductId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Tab { get; set; }
}

public record Kpi(string Label, string Value, string? Hint, string Tone, string? View, int? AgeMin = null, int? AgeMax = null);
public record InfoRow(string Label, int Count, double Pct, string Tone, string Icon, string? View);
public record GaugeSeg(string Label, int Value, string Tone, string? View);
public record BarPoint(string Label, int Value);
public record MetricLine(string Label, int Num, int Den, string Tone, string? View);
public record TypeRow(TicketType Type, int Total, int Open, int Resolved, int Closed, double ClosurePct, double AvgOpenAgeDays);
public record MatrixRow(string Label, int[] Cells, int Total);
public record TrendSeries(string Name, string Tone, int[] Values);
public record EcdTableVm(string FirstColumn, IReadOnlyList<EcdRow> Rows);
public record EcdRow(string Label, int Tickets, int Revised, int Revisions, int SlipDays);
public record AgeBucket(string Label, int Min, int? Max);
public record AgingMatrixVm(IReadOnlyList<AgeBucket> Buckets, IReadOnlyList<MatrixRow> Rows, string FirstColumn);
public record BarChartVm(IReadOnlyList<BarPoint> Bars, double? Avg);
public record LineChartVm(IReadOnlyList<string> Labels, IReadOnlyList<TrendSeries> Series);

public class DashboardVm
{
    public bool IsEsyasoft { get; set; }
    public DashboardFilter Filter { get; set; } = new();
    public List<Product> Products { get; set; } = new();
    public List<Client> Clients { get; set; } = new();

    // Overview
    public int Total { get; set; }
    public List<InfoRow> Info { get; set; } = new();
    public List<BarPoint> Daily { get; set; } = new();
    public double DailyAvg { get; set; }
    public string HealthTitle { get; set; } = "";
    public List<GaugeSeg> Health { get; set; } = new();
    public List<TypeRow> TypeRows { get; set; } = new();
    public List<string> TrendLabels { get; set; } = new();
    public List<TrendSeries> Trend { get; set; } = new();
    public List<GaugeSeg> ClosureGauge { get; set; } = new();

    // Pendency & aging
    public List<AgeBucket> Buckets { get; set; } = new();
    public int[] BucketCounts { get; set; } = Array.Empty<int>();
    public List<Kpi> AgingKpis { get; set; } = new();
    public List<MatrixRow> AgingByType { get; set; } = new();
    public List<string> AgingTypeColumns { get; set; } = new();
    public List<MatrixRow> AgingByProduct { get; set; } = new();
    public List<MatrixRow> AgingByClient { get; set; } = new();
    public List<MatrixRow> AgingByAssignee { get; set; } = new();

    // Closure
    public List<Kpi> ClosureKpis { get; set; } = new();
    public List<MetricLine> ClosureLines { get; set; } = new();

    // Expected closure date tracking
    public List<Kpi> EcdKpis { get; set; } = new();
    public List<BarPoint> EcdDistribution { get; set; } = new();
    public List<GaugeSeg> EcdGauge { get; set; } = new();
    public List<EcdRow> EcdByProduct { get; set; } = new();
    public List<EcdRow> EcdByClient { get; set; } = new();
    public List<EcdRow> EcdByEngineer { get; set; } = new();
    public List<ExpectedDateChange> RecentEcdChanges { get; set; } = new();

    // Queues
    public List<Kpi> Queues { get; set; } = new();
    public List<Ticket> Recent { get; set; } = new();
}

// ------------------------------------------------------------ admin
public class ClientFormVm
{
    public int? Id { get; set; }
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [Required, StringLength(12, MinimumLength = 2), RegularExpression("^[A-Za-z0-9]+$", ErrorMessage = "Letters and digits only.")]
    public string Code { get; set; } = "";
    [EmailAddress] public string? ContactEmail { get; set; }
    public bool IsActive { get; set; } = true;
}

public class UserFormVm
{
    public int? Id { get; set; }
    [Required, StringLength(150)] public string FullName { get; set; } = "";
    [Required, EmailAddress] public string Email { get; set; } = "";
    [StringLength(30)] public string? Phone { get; set; }
    [StringLength(100)] public string? Designation { get; set; }
    [Required] public string Role { get; set; } = Roles.ClientUser;
    public int? ClientId { get; set; }
    public bool CanAccessVapt { get; set; }
    public bool IsActive { get; set; } = true;
}

public class UserListItem
{
    public ApplicationUser User { get; set; } = null!;
    public string Role { get; set; } = "";
}

public class TempPasswordVm
{
    public string Email { get; set; } = "";
    public string TempPassword { get; set; } = "";
    public string Heading { get; set; } = "";
}

public class SlaEditVm
{
    public List<SlaRow> Rows { get; set; } = new();
}

public class SlaRow
{
    public Priority Priority { get; set; }
    [Range(1, 100000)] public int FirstResponseMinutes { get; set; }
    [Range(1, 1000000)] public int ResolutionMinutes { get; set; }
}
