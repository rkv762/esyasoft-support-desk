using EsyaTicketing.Models;
using EsyaTicketing.ViewModels;

namespace EsyaTicketing.Services;

public static class TicketQueries
{
    public static string Heading(string? view) => view switch
    {
        "open" => "Open / Pending Tickets",
        "mine" => "Assigned to Me",
        "unassigned" => "Unassigned Tickets",
        "waiting" => "Waiting for Client",
        "inprogress" => "In Progress",
        "atrisk" => "SLA At Risk",
        "breached" => "SLA Breached / Past Target",
        "reopened" => "Reopened Tickets",
        "resolved" => "Resolved – Awaiting Confirmation",
        "closed" => "Closed Tickets",
        "done" => "Resolved & Closed Tickets",
        "p1p2" => "Open P1 / P2 Tickets",
        "ecdchanged" => "Tickets With Revised Expected Closure Date",
        "ecdmulti" => "Expected Closure Revised 2+ Times",
        "ecdpast" => "Open – Past Expected Closure Date",
        _ => "All Tickets"
    };

    /// <summary>Applies list filters. Tenant isolation is NOT done here - it comes from the DbContext query filters.</summary>
    public static IQueryable<Ticket> Apply(IQueryable<Ticket> q, TicketListQuery f, ICurrentUser me, DateTime now)
    {
        var open = StatusExt.OpenSet;
        var uid = me.UserId;

        switch (f.View)
        {
            case "open": q = q.Where(t => open.Contains(t.Status)); break;
            case "mine": q = q.Where(t => open.Contains(t.Status) && t.AssigneeId == uid); break;
            case "unassigned": q = q.Where(t => open.Contains(t.Status) && t.AssigneeId == null); break;
            case "waiting": q = q.Where(t => t.Status == TicketStatus.WaitingForClient); break;
            case "inprogress": q = q.Where(t => t.Status == TicketStatus.InProgress); break;
            case "atrisk": q = q.Where(t => open.Contains(t.Status) && t.PausedAt == null && now >= t.SlaAtRiskAt && now <= t.ResolutionDue); break;
            case "breached": q = q.Where(t => open.Contains(t.Status) && t.PausedAt == null && now > t.ResolutionDue); break;
            case "reopened": q = q.Where(t => t.Status == TicketStatus.Reopened); break;
            case "resolved": q = q.Where(t => t.Status == TicketStatus.Resolved); break;
            case "closed": q = q.Where(t => t.Status == TicketStatus.Closed); break;
            case "done": q = q.Where(t => t.Status == TicketStatus.Resolved || t.Status == TicketStatus.Closed); break;
            case "ecdchanged": q = q.Where(t => t.EcdChangeCount > 0); break;
            case "ecdmulti": q = q.Where(t => t.EcdChangeCount >= 2); break;
            case "ecdpast": q = q.Where(t => open.Contains(t.Status) && t.ExpectedClosureDate != null && t.ExpectedClosureDate < now); break;
            case "p1p2": q = q.Where(t => open.Contains(t.Status) && t.Priority <= Priority.P2); break;
        }

        if (f.Status is TicketStatus s) q = q.Where(t => t.Status == s);
        if (f.Priority is Priority p) q = q.Where(t => t.Priority == p);
        if (f.Type is TicketType ty) q = q.Where(t => t.Type == ty);
        if (f.ProductId is int pid) q = q.Where(t => t.ProductId == pid);

        if (me.IsEsyasoft)
        {
            if (f.ClientId is int cid) q = q.Where(t => t.ClientId == cid);
            if (f.Assignee == "me") q = q.Where(t => t.AssigneeId == uid);
            else if (f.Assignee == "none") q = q.Where(t => t.AssigneeId == null);
            else if (int.TryParse(f.Assignee, out var aid)) q = q.Where(t => t.AssigneeId == aid);
        }

        if (f.AgeMin is int amin)
        {
            var cutoff = now.AddDays(-amin);
            q = q.Where(t => t.CreatedAt <= cutoff);
        }
        if (f.AgeMax is int amax)
        {
            var cutoff = now.AddDays(-(amax + 1));
            q = q.Where(t => t.CreatedAt > cutoff);
        }
        if (f.From is DateTime from)
        {
            var fromUtc = Fmt.ToUtc(from.Date);
            q = q.Where(t => t.CreatedAt >= fromUtc);
        }
        if (f.To is DateTime to)
        {
            var toUtc = Fmt.ToUtc(to.Date.AddDays(1));
            q = q.Where(t => t.CreatedAt < toUtc);
        }

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var term = f.Q.Trim();
            q = q.Where(t => t.TicketNumber.Contains(term) || t.Summary.Contains(term) ||
                             t.Description.Contains(term) || t.Comments.Any(c => c.Body.Contains(term)));
        }

        return f.Sort switch
        {
            "created" => q.OrderByDescending(t => t.CreatedAt),
            "oldest" => q.OrderBy(t => t.CreatedAt),
            "priority" => q.OrderBy(t => t.Priority).ThenBy(t => t.ResolutionDue),
            "due" => q.OrderBy(t => t.ResolutionDue),
            "ecd" => q.OrderBy(t => t.ExpectedClosureDate),
            _ => q.OrderByDescending(t => t.UpdatedAt)
        };
    }
}
