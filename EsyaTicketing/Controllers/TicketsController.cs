using System.Text;
using EsyaTicketing.Data;
using EsyaTicketing.Models;
using EsyaTicketing.Services;
using EsyaTicketing.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Controllers;

public class TicketsController(
    AppDbContext db, ICurrentUser me, TicketService tickets, IFileStore files, AuditService audit) : Controller
{
    private const int PageSize = 15;

    // ------------------------------------------------------------------ list / export
    public async Task<IActionResult> Index(TicketListQuery query)
    {
        var q = TicketQueries.Apply(
            db.Tickets.AsNoTracking().Include(t => t.Client).Include(t => t.Product).Include(t => t.Assignee),
            query, me, DateTime.UtcNow);

        var page = Math.Max(1, query.Page);
        var total = await q.CountAsync();
        var items = await q.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();

        var vm = new TicketListVm
        {
            Query = query,
            Heading = TicketQueries.Heading(query.View),
            Result = new Pager<Ticket> { Items = items, Page = page, PageSize = PageSize, Total = total },
            Products = await db.Products.AsNoTracking().Where(p => p.Code != ProductCodes.Vapt || me.HasVaptAccess).OrderBy(p => p.Name).ToListAsync(),
            Clients = me.IsEsyasoft ? await db.Clients.AsNoTracking().OrderBy(c => c.Name).ToListAsync() : new(),
            Engineers = me.IsEsyasoft ? await Engineers() : new()
        };
        return View(vm);
    }

    public async Task<IActionResult> Export(TicketListQuery query)
    {
        var q = TicketQueries.Apply(
            db.Tickets.AsNoTracking().Include(t => t.Client).Include(t => t.Product).Include(t => t.Assignee).Include(t => t.Reporter),
            query, me, DateTime.UtcNow);
        var rows = await q.Take(10000).ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Ticket,Client,Product,Type,Environment,Priority,Status,Summary,Reporter,Assignee,Created,Expected Closure,ECD Revisions,Resolved,Closed,Age (days)");
        var now = DateTime.UtcNow;
        foreach (var t in rows)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                t.TicketNumber, t.Client.Name, t.Product.Name, Fmt.Label(t.Type), t.Environment.ToString(), t.Priority.ToString(),
                Fmt.Label(t.Status), t.Summary, t.Reporter.FullName, t.Assignee?.FullName ?? "",
                Fmt.Dt(t.CreatedAt), Fmt.D(t.ExpectedClosureDate), t.EcdChangeCount.ToString(), Fmt.Dt(t.ResolvedAt), Fmt.Dt(t.ClosedAt),
                t.Status.IsOpen() ? Math.Floor((now - t.CreatedAt).TotalDays).ToString() : ""
            }.Select(Csv)));
        }
        audit.Add("TicketsExported", "Ticket", null, $"{rows.Count} rows");
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv",
            $"tickets-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    /// <summary>Quotes a CSV cell and neutralises spreadsheet formula injection.</summary>
    private static string Csv(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }

    // ------------------------------------------------------------------ create
    [HttpGet]
    public async Task<IActionResult> Create() => View(await CreatePage(new CreateTicketVm(), new()));

    [HttpPost, RequestSizeLimit(300_000_000), RequestFormLimits(MultipartBodyLengthLimit = 300_000_000)]
    public async Task<IActionResult> Create(CreateTicketVm form, List<IFormFile> uploads)
    {
        var products = await db.Products.AsNoTracking().ToListAsync();
        var product = products.FirstOrDefault(p => p.Id == form.ProductId);
        var extra = product is null ? new Dictionary<string, string>() : ProductFieldCatalog.Collect(product.Code, Request.Form);

        if (me.IsEsyasoft && form.ClientId is null) ModelState.AddModelError("ClientId","Select the client this ticket is for.");
        if (!ModelState.IsValid || product is null) return View(await CreatePage(form, extra));

        var result = await tickets.CreateAsync(form, uploads, extra, product.Id);
        if (result.Ticket is null)
        {
            ModelState.AddModelError("", result.Error ?? "Could not create the ticket.");
            return View(await CreatePage(form, extra));
        }
        TempData["Success"] = $"Ticket {result.Ticket.TicketNumber} has been raised. Esyasoft has been notified.";
        return RedirectToAction(nameof(Details), new { id = result.Ticket.Id });
    }

    private async Task<CreateTicketPageVm> CreatePage(CreateTicketVm form, Dictionary<string, string> extra) => new()
    {
        Form = form,
        Extra = extra,
        // VAPT is only offered to people who hold VAPT access.
        Products = await db.Products.AsNoTracking().Include(p => p.Modules)
            .Where(p => p.IsActive && (p.Code != ProductCodes.Vapt || me.HasVaptAccess)).OrderBy(p => p.Id).ToListAsync(),
        Clients = me.IsEsyasoft ? await db.Clients.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync() : new()
    };

    [HttpGet]
    public async Task<IActionResult> Similar(int productId, int? clientId, string? q)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length < 6) return Json(Array.Empty<object>());
        return Json(await tickets.SimilarAsync(productId, clientId, q));
    }

    // ------------------------------------------------------------------ details
    public async Task<IActionResult> Details(int id)
    {
        var t = await db.Tickets
            .Include(x => x.Client).Include(x => x.Product).Include(x => x.Module)
            .Include(x => x.Reporter).Include(x => x.Assignee)
            .Include(x => x.Comments).ThenInclude(c => c.Author)
            .Include(x => x.Comments).ThenInclude(c => c.Attachments)
            .Include(x => x.Events).ThenInclude(e => e.Actor)
            .Include(x => x.Attachments)
            .Include(x => x.ExpectedDateChanges).ThenInclude(c => c.ChangedBy)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id);
        if (t is null) return NotFound();   // other tenants' tickets are indistinguishable from non-existent ones

        var now = DateTime.UtcNow;
        var timeline = new List<TimelineItem>();
        foreach (var c in t.Comments)
            timeline.Add(new TimelineItem(c.CreatedAt, "comment", c.Author.FullName, c.Author.UserType == UserType.Esyasoft, c.Body, c.IsInternal, c.Attachments));
        foreach (var e in t.Events)
            timeline.Add(new TimelineItem(e.CreatedAt, "event", e.Actor?.FullName ?? "System", e.Actor?.UserType == UserType.Esyasoft || e.Actor is null, e.Detail, false, new()));

        var withinWindow = (now - (t.ResolvedAt ?? t.ClosedAt ?? now)).TotalDays <= (HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue<int?>("Tickets:ReopenWindowDays") ?? 15);
        var canClose = me.IsInRole(Roles.ProductOwner) || me.IsInRole(Roles.EsyAdmin);

        var vm = new TicketDetailsVm
        {
            Ticket = t,
            Timeline = timeline.OrderBy(x => x.When).ToList(),
            Attachments = t.Attachments.Where(a => a.CommentId == null).ToList(),
            Extra = ProductFieldCatalog.Describe(t.Product.Code, t.ExtraFieldsJson),
            Sla = Sla.State(t, now),
            EcdChanges = t.ExpectedDateChanges.OrderByDescending(c => c.ChangedAt).ToList(),
            CanChangeEcd = me.IsEsyasoft && !t.Status.IsDiscarded() && t.Status != TicketStatus.Closed,
            NextStatuses = me.IsEsyasoft ? TicketWorkflow.EsyasoftNext(t.Status, canClose).ToList() : new(),
            Engineers = me.IsEsyasoft ? await Engineers(t.IsRestricted) : new(),
            CanComment = me.IsEsyasoft || t.Status is not (TicketStatus.Closed or TicketStatus.Cancelled),
            CanConfirm = me.IsClientSide && t.Status == TicketStatus.Resolved,
            CanReopen = me.IsClientSide && t.Status is TicketStatus.Resolved or TicketStatus.Closed && withinWindow,
            CanCancel = me.IsClientSide && t.Status == TicketStatus.New
        };
        return View(vm);
    }

    // ------------------------------------------------------------------ comments & files
    [HttpPost, RequestSizeLimit(300_000_000), RequestFormLimits(MultipartBodyLengthLimit = 300_000_000)]
    public async Task<IActionResult> Comment(int id, string? body, bool internalNote, List<IFormFile> uploads)
        => Done(await tickets.AddCommentAsync(id, body, internalNote, uploads), id, "Comment added.");

    [HttpGet]
    public async Task<IActionResult> Download(int id)
    {
        var a = await db.Attachments.AsNoTracking().Include(x => x.Ticket).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        var stream = files.Open(a.StoredName);
        if (stream is null) return NotFound();

        audit.Add("AttachmentDownloaded", "Ticket", a.Ticket.TicketNumber, a.FileName);
        await db.SaveChangesAsync();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(stream, "application/octet-stream", a.FileName);
    }

    // ------------------------------------------------------------------ Esyasoft actions
    [HttpPost, Authorize(Policy = Policies.Esyasoft)]
    public async Task<IActionResult> ChangeStatus(int id, StatusChangeVm vm)
        => Done(await tickets.ChangeStatusAsync(id, vm), id, "Status updated.");

    [HttpPost, Authorize(Policy = Policies.Esyasoft)]
    public async Task<IActionResult> Assign(int id, int? assigneeId)
        => Done(await tickets.AssignAsync(id, assigneeId), id, "Assignment updated.");

    [HttpPost, Authorize(Policy = Policies.Esyasoft)]
    public async Task<IActionResult> ChangeExpectedClosure(int id, DateTime? newDate, string? reason)
        => Done(await tickets.ChangeExpectedClosureAsync(id, newDate, reason), id, "Expected closure date updated.");

    [HttpPost, Authorize(Policy = Policies.Esyasoft)]
    public async Task<IActionResult> ChangePriority(int id, Priority priority, string? reason)
        => Done(await tickets.ChangePriorityAsync(id, priority, reason), id, "Priority updated.");

    // ------------------------------------------------------------------ client actions
    [HttpPost]
    public async Task<IActionResult> Confirm(int id, int? rating, string? feedback)
        => Done(await tickets.ConfirmClosureAsync(id, rating, feedback), id, "Thank you – the ticket is now closed.");

    [HttpPost]
    public async Task<IActionResult> Reopen(int id, string? reason)
        => Done(await tickets.ReopenAsync(id, reason), id, "Ticket reopened.");

    [HttpPost]
    public async Task<IActionResult> Cancel(int id)
        => Done(await tickets.CancelAsync(id), id, "Ticket cancelled.");

    private IActionResult Done(Result r, int id, string okMessage)
    {
        if (r.Ok) TempData["Success"] = okMessage; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<List<ApplicationUser>> Engineers(bool vaptOnly = false) =>
        await db.Users.AsNoTracking()
            .Where(u => u.UserType == UserType.Esyasoft && u.IsActive && (!vaptOnly || u.CanAccessVapt))
            .OrderBy(u => u.FullName).ToListAsync();
}
