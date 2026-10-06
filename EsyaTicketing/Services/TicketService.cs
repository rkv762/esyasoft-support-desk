using EsyaTicketing.Data;
using EsyaTicketing.Models;
using EsyaTicketing.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Services;

public record Result(bool Ok, string? Error = null)
{
    public static Result Success() => new(true);
    public static Result Fail(string error) => new(false, error);
}

public record CreateResult(Ticket? Ticket, string? Error);

/// <summary>
/// All ticket business rules live here: workflow, SLA pause/resume, remarks, reopen window, assignment.
/// Every query goes through AppDbContext, so tenant isolation filters always apply.
/// </summary>
public class TicketService(
    AppDbContext db, ICurrentUser me, IFileStore files, INotifier notifier, AuditService audit, IConfiguration cfg)
{
    private int ReopenWindowDays => cfg.GetValue<int?>("Tickets:ReopenWindowDays") ?? 15;
    private bool CanClose => me.IsInRole(Roles.ProductOwner) || me.IsInRole(Roles.EsyAdmin);

    // ------------------------------------------------------------------ create
    public async Task<CreateResult> CreateAsync(CreateTicketVm vm, IReadOnlyList<IFormFile> uploads, Dictionary<string, string> extra, int productId)
    {
        var clientId = me.IsClientSide ? me.ClientId : vm.ClientId;
        if (clientId is null) return new(null, "Please select a client.");
        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == clientId && c.IsActive);
        if (client is null) return new(null, "Client not found or inactive.");

        var product = await db.Products.Include(p => p.Modules).FirstOrDefaultAsync(p => p.Id == productId && p.IsActive);
        if (product is null) return new(null, "Please select a product.");
        if (vm.ModuleId is int mid && product.Modules.All(m => m.Id != mid))
            return new(null, "The selected module does not belong to this product.");

        var restricted = product.Code == ProductCodes.Vapt;
        if (restricted && !me.HasVaptAccess)
            return new(null, "You are not authorised to raise VAPT tickets. Please contact your administrator.");

        var fileErrors = await files.ValidateAsync(uploads);
        if (fileErrors.Count > 0) return new(null, string.Join(" ", fileErrors));

        var priority = vm.Priority;
        var policy = await db.SlaPolicies.FirstAsync(p => p.Priority == priority);
        var now = DateTime.UtcNow;

        var t = new Ticket
        {
            ClientId = client.Id,
            ProductId = product.Id,
            ModuleId = vm.ModuleId,
            Environment = vm.Environment,
            Type = vm.Type,
            Summary = vm.Summary.Trim(),
            Description = vm.Description.Trim(),
            StepsToReproduce = Clean(vm.StepsToReproduce),
            ExpectedResult = Clean(vm.ExpectedResult),
            ActualResult = Clean(vm.ActualResult),
            Severity = Sla.SeverityFor(priority),
            Priority = priority,
            AffectedScope = Clean(vm.AffectedScope),
            OccurredAt = vm.OccurredAt is DateTime o ? Fmt.ToUtc(o) : null,
            ProductVersion = Clean(vm.ProductVersion),
            ExternalRef = Clean(vm.ExternalRef),
            ExtraFieldsJson = ProductFieldCatalog.ToJson(extra),
            IsRestricted = restricted,
            ReporterId = me.UserId!.Value,
            ReporterPhone = Clean(vm.ReporterPhone),
            CcEmails = Clean(vm.CcEmails),
            Status = TicketStatus.New,
            CreatedAt = now,
            UpdatedAt = now,
            SlaStartAt = now
        };
        Sla.Apply(t, policy);
        t.ExpectedClosureDate = t.OriginalExpectedClosureDate = Fmt.EndOfDayUtc(t.ResolutionDue);
        t.Events.Add(new TicketEvent { ActorId = me.UserId, EventType = "Created", CreatedAt = now, Detail = $"Ticket raised ({Fmt.Label(vm.Type)}, {Fmt.Pri(priority)})." });
        db.Tickets.Add(t);

        // Ticket number: ESY-<CLIENT>-<PRODUCT>-<YYMM>-<seq>. A unique index guards against races; retry on collision.
        var prefix = $"ESY-{client.Code.ToUpperInvariant()}-{product.Code}-{Fmt.ToLocal(now):yyMM}-";
        // The unique index on TicketNumber is the source of truth. Each attempt re-reads the current highest
        // sequence; if another request grabbed the number first we back off briefly and take the next one.
        for (var attempt = 0; ; attempt++)
        {
            var last = await db.Tickets.IgnoreQueryFilters().Where(x => x.TicketNumber.StartsWith(prefix))
                .OrderByDescending(x => x.TicketNumber.Length).ThenByDescending(x => x.TicketNumber)
                .Select(x => x.TicketNumber).FirstOrDefaultAsync();
            var next = last is not null && int.TryParse(last[prefix.Length..], out var lastSeq) ? lastSeq + 1 : 1;
            t.TicketNumber = prefix + next.ToString("D4");
            try
            {
                await db.SaveChangesAsync();
                break;
            }
            catch (DbUpdateException ex) when (attempt < 40 && IsDuplicateTicketNumber(ex))
            {
                await Task.Delay(Random.Shared.Next(5, 60));
            }
        }

        audit.Add("TicketCreated", "Ticket", t.TicketNumber, $"{product.Code} / {Fmt.Label(vm.Type)} / {priority}");
        foreach (var f in uploads) await AddAttachment(t.Id, null, f, now);
        await db.SaveChangesAsync();

        var recipients = (await EsyEmails()).Concat(Cc(t));
        await notifier.NotifyAsync(recipients, $"[{t.TicketNumber}] New {Fmt.Pri(priority)} ticket: {t.Summary}",
            $"{client.Name} raised a {Fmt.Label(vm.Type)} against {product.Name}.");
        return new(t, null);
    }

    // ------------------------------------------------------------------ comments
    public async Task<Result> AddCommentAsync(int ticketId, string? body, bool internalNote, IReadOnlyList<IFormFile> uploads)
    {
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");
        if (string.IsNullOrWhiteSpace(body)) return Result.Fail("Please enter a comment.");
        if (body.Length > 8000) return Result.Fail("Comment is too long (max 8000 characters).");
        if (internalNote && !me.IsEsyasoft) return Result.Fail("Only Esyasoft users can add internal notes.");
        if (me.IsClientSide && t.Status is TicketStatus.Closed or TicketStatus.Cancelled)
            return Result.Fail("This ticket is closed. Reopen it to add comments.");

        var errs = await files.ValidateAsync(uploads);
        if (errs.Count > 0) return Result.Fail(string.Join(" ", errs));

        var now = DateTime.UtcNow;
        var c = new TicketComment { TicketId = t.Id, AuthorId = me.UserId!.Value, Body = body.Trim(), IsInternal = internalNote, CreatedAt = now };
        db.Comments.Add(c);
        await db.SaveChangesAsync();
        foreach (var f in uploads) await AddAttachment(t.Id, c.Id, f, now);

        if (me.IsEsyasoft && !internalNote && t.FirstResponseAt == null) t.FirstResponseAt = now;

        // A client reply on a ticket that was waiting for them puts it back in progress and restarts the SLA clock.
        if (me.IsClientSide && t.Status == TicketStatus.WaitingForClient)
        {
            t.Status = TicketStatus.InProgress;
            Sla.Resume(t, now);
            AddEvent(t, "StatusChanged", "Status changed from Waiting for Client to In Progress (client replied).");
        }
        t.UpdatedAt = now;
        audit.Add(internalNote ? "InternalNoteAdded" : "CommentAdded", "Ticket", t.TicketNumber);
        await db.SaveChangesAsync();

        if (!internalNote)
        {
            var to = me.IsClientSide ? await AssigneeOrTeamEmails(t) : await ReporterEmails(t);
            await notifier.NotifyAsync(to, $"[{t.TicketNumber}] New comment", $"{me.Name}: {Truncate(c.Body, 300)}");
        }
        return Result.Success();
    }

    // ------------------------------------------------------------------ status (Esyasoft)
    public async Task<Result> ChangeStatusAsync(int ticketId, StatusChangeVm vm)
    {
        if (!me.IsEsyasoft) return Result.Fail("Not allowed.");
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");

        var from = t.Status;
        var to = vm.NewStatus;
        if (!TicketWorkflow.EsyasoftNext(from, CanClose).Contains(to))
            return Result.Fail($"A ticket cannot move from {Fmt.Label(from)} to {Fmt.Label(to)}.");

        var remark = Clean(vm.Remark);
        switch (to)
        {
            case TicketStatus.Resolved:
                if (string.IsNullOrWhiteSpace(vm.ResolutionSummary)) return Result.Fail("A resolution summary is required to resolve a ticket.");
                if (vm.RootCause is null) return Result.Fail("Select a root-cause category.");
                if (vm.ResolutionType is null) return Result.Fail("Select a resolution type.");
                break;
            case TicketStatus.WaitingForClient:
                if (remark is null) return Result.Fail("Tell the client exactly what information you need (remark is required).");
                break;
            case TicketStatus.OnHold or TicketStatus.Rejected:
                if (remark is null) return Result.Fail($"A remark explaining why the ticket is {Fmt.Label(to).ToLowerInvariant()} is required.");
                break;
            case TicketStatus.Duplicate:
                if (string.IsNullOrWhiteSpace(vm.ParentTicketNumber)) return Result.Fail("Enter the ticket number this duplicates.");
                var parent = vm.ParentTicketNumber.Trim();
                if (string.Equals(parent, t.TicketNumber, StringComparison.OrdinalIgnoreCase)) return Result.Fail("A ticket cannot duplicate itself.");
                if (!await db.Tickets.AnyAsync(x => x.TicketNumber == parent)) return Result.Fail($"Ticket {parent} was not found.");
                t.ParentTicketNumber = parent;
                break;
            case TicketStatus.Reopened:
                if (remark is null) return Result.Fail("A reason is required to reopen a ticket.");
                break;
        }

        var now = DateTime.UtcNow;
        if (to is TicketStatus.WaitingForClient or TicketStatus.OnHold) Sla.Pause(t, now); else Sla.Resume(t, now);

        switch (to)
        {
            case TicketStatus.Resolved:
                t.ResolvedAt = now; t.ClosedAt = null;
                t.ResolutionSummary = vm.ResolutionSummary!.Trim();
                t.RootCause = vm.RootCause; t.ResolutionType = vm.ResolutionType;
                t.FixedInVersion = Clean(vm.FixedInVersion);
                break;
            case TicketStatus.Closed:
                t.ClosedAt = now; t.ResolvedAt ??= now;
                break;
            case TicketStatus.Reopened:
                ApplyReopen(t, now);
                break;
            case TicketStatus.InProgress when from == TicketStatus.Resolved:
                t.ResolvedAt = null; t.ClosedAt = null;
                break;
        }

        t.Status = to;
        t.FirstResponseAt ??= now;
        t.UpdatedAt = now;
        AddEvent(t, "StatusChanged", $"Status changed from {Fmt.Label(from)} to {Fmt.Label(to)}.");
        if (remark is not null)
            db.Comments.Add(new TicketComment { TicketId = t.Id, AuthorId = me.UserId!.Value, Body = remark, IsInternal = vm.RemarkInternal, CreatedAt = now });
        audit.Add("StatusChanged", "Ticket", t.TicketNumber, $"{from} -> {to}");
        await db.SaveChangesAsync();

        await notifier.NotifyAsync(await ReporterEmails(t), $"[{t.TicketNumber}] Status: {Fmt.Label(to)}",
            to == TicketStatus.Resolved ? $"Resolved: {Truncate(t.ResolutionSummary ?? "", 300)} Please confirm closure or reopen." : remark ?? "");
        return Result.Success();
    }

    // ------------------------------------------------------------------ client actions
    public async Task<Result> ConfirmClosureAsync(int ticketId, int? rating, string? comment)
    {
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");
        if (t.Status != TicketStatus.Resolved) return Result.Fail("Only resolved tickets can be closed.");
        var now = DateTime.UtcNow;
        t.Status = TicketStatus.Closed; t.ClosedAt = now; t.UpdatedAt = now;
        if (rating is >= 1 and <= 5) { t.CsatRating = rating; t.CsatComment = Clean(comment); }
        AddEvent(t, "Closed", "Closure confirmed by client.");
        audit.Add("ClosureConfirmed", "Ticket", t.TicketNumber);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    public async Task<Result> ReopenAsync(int ticketId, string? reason)
    {
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");
        if (t.Status is not (TicketStatus.Resolved or TicketStatus.Closed)) return Result.Fail("Only resolved or closed tickets can be reopened.");
        if (string.IsNullOrWhiteSpace(reason)) return Result.Fail("Please tell us why the ticket is being reopened.");

        var now = DateTime.UtcNow;
        var since = t.ResolvedAt ?? t.ClosedAt ?? now;
        if (me.IsClientSide && (now - since).TotalDays > ReopenWindowDays)
            return Result.Fail($"Tickets can only be reopened within {ReopenWindowDays} days of resolution. Please raise a new ticket and reference {t.TicketNumber}.");

        ApplyReopen(t, now);
        t.Status = TicketStatus.Reopened; t.UpdatedAt = now;
        AddEvent(t, "Reopened", "Ticket reopened.");
        db.Comments.Add(new TicketComment { TicketId = t.Id, AuthorId = me.UserId!.Value, Body = "Reopened: " + reason.Trim(), CreatedAt = now });
        audit.Add("TicketReopened", "Ticket", t.TicketNumber);
        await db.SaveChangesAsync();
        await notifier.NotifyAsync(await AssigneeOrTeamEmails(t), $"[{t.TicketNumber}] Reopened by client", reason.Trim());
        return Result.Success();
    }

    public async Task<Result> CancelAsync(int ticketId)
    {
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");
        if (t.Status != TicketStatus.New) return Result.Fail("A ticket can only be cancelled before Esyasoft acknowledges it.");
        t.Status = TicketStatus.Cancelled; t.UpdatedAt = DateTime.UtcNow;
        AddEvent(t, "Cancelled", "Ticket cancelled by client.");
        audit.Add("TicketCancelled", "Ticket", t.TicketNumber);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    // ------------------------------------------------------------------ assignment / priority (Esyasoft)
    public async Task<Result> AssignAsync(int ticketId, int? assigneeId)
    {
        if (!me.IsEsyasoft) return Result.Fail("Not allowed.");
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");

        string who = "Unassigned";
        string? email = null;
        if (assigneeId is int aid)
        {
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == aid && x.UserType == UserType.Esyasoft && x.IsActive);
            if (u is null) return Result.Fail("Assignee not found.");
            if (t.IsRestricted && !u.CanAccessVapt) return Result.Fail("That engineer does not have VAPT access.");
            who = u.FullName; email = u.Email;
        }
        t.AssigneeId = assigneeId;
        t.UpdatedAt = DateTime.UtcNow;
        AddEvent(t, "Assigned", assigneeId is null ? "Ticket unassigned." : $"Ticket assigned to {who}.");
        audit.Add("TicketAssigned", "Ticket", t.TicketNumber, who);
        await db.SaveChangesAsync();
        if (email is not null) await notifier.NotifyAsync(new[] { email }, $"[{t.TicketNumber}] Assigned to you", t.Summary);
        return Result.Success();
    }

    public async Task<Result> ChangePriorityAsync(int ticketId, Priority priority, string? reason)
    {
        if (!me.IsEsyasoft) return Result.Fail("Not allowed.");
        if (string.IsNullOrWhiteSpace(reason)) return Result.Fail("A reason is required to change priority.");
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");
        if (t.Priority == priority) return Result.Fail("Priority is unchanged.");
        var policy = await db.SlaPolicies.FirstAsync(p => p.Priority == priority);
        var old = t.Priority;
        t.Priority = priority;
        Sla.Apply(t, policy);
        t.UpdatedAt = DateTime.UtcNow;
        AddEvent(t, "PriorityChanged", $"Priority changed from {old} to {priority}. Reason: {reason.Trim()}");
        audit.Add("PriorityChanged", "Ticket", t.TicketNumber, $"{old} -> {priority}");
        await db.SaveChangesAsync();
        return Result.Success();
    }

    // ------------------------------------------------------------------ expected closure date (Esyasoft)
    public async Task<Result> ChangeExpectedClosureAsync(int ticketId, DateTime? newDate, string? reason)
    {
        if (!me.IsEsyasoft) return Result.Fail("Not allowed.");
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t is null) return Result.Fail("Ticket not found.");
        if (t.Status.IsDiscarded() || t.Status == TicketStatus.Closed) return Result.Fail("The expected closure date cannot be changed on a closed ticket.");
        if (newDate is null) return Result.Fail("Choose the new expected closure date.");
        if (string.IsNullOrWhiteSpace(reason)) return Result.Fail("A reason is required whenever the expected closure date changes.");
        if (reason.Trim().Length > 500) return Result.Fail("Reason is too long (max 500 characters).");
        if (newDate.Value.Date < Fmt.ToLocal(t.CreatedAt).Date) return Result.Fail("The expected closure date cannot be before the ticket was raised.");

        var now = DateTime.UtcNow;
        var newUtc = Fmt.EndOfLocalDayUtc(newDate.Value);
        var previous = t.ExpectedClosureDate;
        if (previous is not null && Fmt.DaysBetween(previous.Value, newUtc) == 0) return Result.Fail("That is already the expected closure date.");

        var shift = previous is null ? 0 : Fmt.DaysBetween(previous.Value, newUtc);
        db.ExpectedDateChanges.Add(new ExpectedDateChange
        {
            TicketId = t.Id, PreviousDate = previous, NewDate = newUtc, DaysShift = shift,
            Reason = reason.Trim(), ChangedById = me.UserId!.Value, ChangedAt = now
        });
        // The very first date set on a ticket that had none is the baseline, not a revision.
        if (previous is null) t.OriginalExpectedClosureDate = newUtc; else t.EcdChangeCount++;
        t.ExpectedClosureDate = newUtc;
        t.UpdatedAt = now;
        AddEvent(t, "ExpectedDateChanged",
            previous is null
                ? $"Expected closure date set to {Fmt.D(newUtc)}. Reason: {reason.Trim()}"
                : $"Expected closure date changed from {Fmt.D(previous)} to {Fmt.D(newUtc)} ({(shift >= 0 ? "+" : "")}{shift} days). Reason: {reason.Trim()}");
        audit.Add("ExpectedClosureChanged", "Ticket", t.TicketNumber, $"{Fmt.D(previous)} -> {Fmt.D(newUtc)}");
        await db.SaveChangesAsync();

        await notifier.NotifyAsync(await ReporterEmails(t), $"[{t.TicketNumber}] Expected closure date: {Fmt.D(newUtc)}",
            $"Previously {Fmt.D(previous)}. Reason: {reason.Trim()}");
        return Result.Success();
    }

    // ------------------------------------------------------------------ duplicate suggestions
    public async Task<List<object>> SimilarAsync(int productId, int? clientId, string text)
    {
        var words = text.Split(new[] { ' ', ',', '.', '-', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4).Select(w => w.ToLowerInvariant()).Distinct().ToList();
        if (words.Count == 0) return new();

        var open = StatusExt.OpenSet;
        var q = db.Tickets.AsNoTracking().Where(t => t.ProductId == productId && open.Contains(t.Status));
        if (me.IsEsyasoft && clientId is int c) q = q.Where(t => t.ClientId == c);
        var candidates = await q.OrderByDescending(t => t.CreatedAt).Take(200)
            .Select(t => new { t.Id, t.TicketNumber, t.Summary, t.Status }).ToListAsync();

        return candidates
            .Select(t => new { t, score = words.Count(w => t.Summary.Contains(w, StringComparison.OrdinalIgnoreCase)) })
            .Where(x => x.score >= 2 || (words.Count == 1 && x.score == 1))
            .OrderByDescending(x => x.score).Take(5)
            .Select(x => (object)new { id = x.t.Id, number = x.t.TicketNumber, summary = x.t.Summary, status = Fmt.Label(x.t.Status) })
            .ToList();
    }

    // ------------------------------------------------------------------ helpers
    private static void ApplyReopen(Ticket t, DateTime now)
    {
        t.ReopenCount++;
        t.ResolvedAt = null; t.ClosedAt = null;
        t.PausedAt = null; t.PausedSeconds = 0;
        t.SlaStartAt = now;
        Sla.Recalc(t);
    }

    private void AddEvent(Ticket t, string type, string detail) =>
        db.Events.Add(new TicketEvent { TicketId = t.Id, ActorId = me.UserId, EventType = type, Detail = detail, CreatedAt = DateTime.UtcNow });

    private async Task AddAttachment(int ticketId, int? commentId, IFormFile f, DateTime now)
    {
        var stored = await files.SaveAsync(f, ticketId);
        db.Attachments.Add(new TicketAttachment
        {
            TicketId = ticketId, CommentId = commentId, FileName = stored.FileName, StoredName = stored.StoredName,
            SizeBytes = stored.Size, UploadedById = me.UserId!.Value, UploadedAt = now
        });
    }

    private static bool IsDuplicateTicketNumber(DbUpdateException ex)
    {
        var msg = ex.InnerException?.Message ?? ex.Message;
        return msg.Contains("TicketNumber", StringComparison.OrdinalIgnoreCase) &&
               (msg.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) || msg.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private static IEnumerable<string> Cc(Ticket t) =>
        (t.CcEmails ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(e => e.Contains('@'));

    private async Task<List<string>> EsyEmails() =>
        await db.Users.Where(u => u.UserType == UserType.Esyasoft && u.IsActive && u.Email != null).Select(u => u.Email!).ToListAsync();

    private async Task<List<string>> ReporterEmails(Ticket t)
    {
        var e = await db.Users.Where(u => u.Id == t.ReporterId && u.Email != null).Select(u => u.Email!).ToListAsync();
        e.AddRange(Cc(t));
        return e;
    }

    private async Task<List<string>> AssigneeOrTeamEmails(Ticket t)
    {
        if (t.AssigneeId is int a)
            return await db.Users.Where(u => u.Id == a && u.Email != null).Select(u => u.Email!).ToListAsync();
        return await EsyEmails();
    }
}
