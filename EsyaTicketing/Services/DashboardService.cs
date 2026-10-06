using EsyaTicketing.Data;
using EsyaTicketing.Models;
using EsyaTicketing.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Services;

public class DashboardService(AppDbContext db, ICurrentUser me)
{
    public static readonly AgeBucket[] Buckets =
    {
        new("0–2 days", 0, 2), new("3–7 days", 3, 7), new("8–15 days", 8, 15),
        new("16–30 days", 16, 30), new("> 30 days", 31, null)
    };

    internal record Row(
        int Id, string Number, int ClientId, int ProductId, TicketType Type, Priority Priority, TicketStatus Status,
        int? AssigneeId, DateTime CreatedAt, DateTime? FirstResponseAt, DateTime FirstResponseDue, DateTime? ResolvedAt,
        DateTime? ClosedAt, DateTime ResolutionDue, DateTime AtRiskAt, DateTime? PausedAt, int ReopenCount,
        DateTime? Ecd, int EcdChanges);

    private static int BucketOf(double ageDays) => ageDays < 3 ? 0 : ageDays < 8 ? 1 : ageDays < 16 ? 2 : ageDays < 31 ? 3 : 4;
    private static double Pct(int n, int d) => d == 0 ? 0 : Math.Round(n * 100.0 / d, 2);

    public async Task<DashboardVm> BuildAsync(DashboardFilter f)
    {
        var now = DateTime.UtcNow;
        var esy = me.IsEsyasoft;

        // Tenant isolation is applied by the DbContext query filter; these are only user-chosen narrowing filters.
        IQueryable<Ticket> q = db.Tickets.AsNoTracking();
        if (esy && f.ClientId is int cid) q = q.Where(t => t.ClientId == cid);
        if (f.ProductId is int pid) q = q.Where(t => t.ProductId == pid);
        if (f.From is DateTime from) { var u = Fmt.ToUtc(from.Date); q = q.Where(t => t.CreatedAt >= u); }
        if (f.To is DateTime to) { var u = Fmt.ToUtc(to.Date.AddDays(1)); q = q.Where(t => t.CreatedAt < u); }

        var rows = await q.Select(t => new Row(
            t.Id, t.TicketNumber, t.ClientId, t.ProductId, t.Type, t.Priority, t.Status, t.AssigneeId, t.CreatedAt,
            t.FirstResponseAt, t.FirstResponseDue, t.ResolvedAt, t.ClosedAt, t.ResolutionDue, t.SlaAtRiskAt, t.PausedAt,
            t.ReopenCount, t.ExpectedClosureDate, t.EcdChangeCount)).ToListAsync();

        var products = await db.Products.AsNoTracking().Where(p => p.Code != ProductCodes.Vapt || me.HasVaptAccess).OrderBy(p => p.Name).ToListAsync();
        var clients = esy ? await db.Clients.AsNoTracking().OrderBy(c => c.Name).ToListAsync() : new List<Client>();
        var users = esy
            ? await db.Users.AsNoTracking().Where(u => u.UserType == UserType.Esyasoft).ToDictionaryAsync(u => u.Id, u => u.FullName)
            : new Dictionary<int, string>();

        var vm = new DashboardVm { IsEsyasoft = esy, Filter = f, Products = products, Clients = clients, Total = rows.Count };

        // ---- shared slices
        var open = rows.Where(r => r.Status.IsOpen()).ToList();
        var resolved = rows.Count(r => r.Status == TicketStatus.Resolved);
        var closed = rows.Count(r => r.Status == TicketStatus.Closed);
        var discarded = rows.Count(r => r.Status.IsDiscarded());
        SlaState St(Row r) => Sla.State(r.Status, r.PausedAt, r.ResolutionDue, r.AtRiskAt, r.ResolvedAt, r.ClosedAt, now);
        double AgeDays(Row r) => (now - r.CreatedAt).TotalDays;

        var breached = open.Count(r => St(r) == SlaState.Breached);
        var atRisk = open.Count(r => St(r) == SlaState.AtRisk);
        var onTrack = open.Count(r => St(r) == SlaState.OnTrack);
        var paused = open.Count(r => St(r) == SlaState.Paused);

        // ---- OVERVIEW: left info card
        vm.Info = new()
        {
            new("Total Tickets Raised", rows.Count, rows.Count == 0 ? 0 : 100, "grey", "layers", "all"),
            new("Resolved & Closed", resolved + closed, Pct(resolved + closed, rows.Count), "green", "check", "done"),
            new("Open / Pending", open.Count, Pct(open.Count, rows.Count), "yellow", "dots", "open"),
            new(esy ? "SLA Breached" : "Past Target Date", breached, Pct(breached, rows.Count), "red", "x", "breached"),
        };

        // ---- OVERVIEW: bar chart (tickets raised, last 10 days)
        var today = Fmt.ToLocal(now).Date;
        var byDay = rows.GroupBy(r => Fmt.ToLocal(r.CreatedAt).Date).ToDictionary(g => g.Key, g => g.Count());
        vm.Daily = Enumerable.Range(0, 10).Select(i => today.AddDays(i - 9))
            .Select(d => new BarPoint(d.ToString("dd-MMM"), byDay.GetValueOrDefault(d))).ToList();
        vm.DailyAvg = Math.Round(vm.Daily.Average(b => (double)b.Value), 1);

        // ---- OVERVIEW: gauges
        if (esy)
        {
            vm.HealthTitle = "Open Tickets – SLA Health";
            vm.Health = new()
            {
                new("On Track", onTrack, "green", "open"),
                new("At Risk", atRisk, "yellow", "atrisk"),
                new("Breached", breached, "red", "breached"),
                new("Paused (waiting)", paused, "blue", "waiting"),
            };
        }
        else
        {
            vm.HealthTitle = "Open Tickets – Where They Are";
            vm.Health = new()
            {
                new("New / Acknowledged", open.Count(r => r.Status is TicketStatus.New or TicketStatus.Acknowledged), "blue", "open"),
                new("In Progress", open.Count(r => r.Status == TicketStatus.InProgress || r.Status == TicketStatus.OnHold), "green", "inprogress"),
                new("Waiting for You", open.Count(r => r.Status == TicketStatus.WaitingForClient), "yellow", "waiting"),
                new("Reopened", open.Count(r => r.Status == TicketStatus.Reopened), "red", "reopened"),
            };
        }
        vm.ClosureGauge = new()
        {
            new("Closed", closed, "green", "closed"),
            new("Resolved – awaiting confirmation", resolved, "blue", "resolved"),
            new("Open / Pending", open.Count, "yellow", "open"),
            new("Rejected / Duplicate / Cancelled", discarded, "grey", null),
        };

        // ---- OVERVIEW: type view + trend
        vm.TypeRows = Enum.GetValues<TicketType>().Select(ty =>
        {
            var set = rows.Where(r => r.Type == ty).ToList();
            var o = set.Where(r => r.Status.IsOpen()).ToList();
            var res = set.Count(r => r.Status == TicketStatus.Resolved);
            var cl = set.Count(r => r.Status == TicketStatus.Closed);
            var denom = set.Count(r => !r.Status.IsDiscarded());
            return new TypeRow(ty, set.Count, o.Count, res, cl, Pct(res + cl, denom), o.Count == 0 ? 0 : Math.Round(o.Average(AgeDays), 1));
        }).ToList();

        var trendDays = Enumerable.Range(0, 30).Select(i => today.AddDays(i - 29)).ToList();
        int[] Series(Func<Row, DateTime?> pick)
        {
            var g = rows.Select(pick).Where(d => d != null).GroupBy(d => Fmt.ToLocal(d!.Value).Date).ToDictionary(x => x.Key, x => x.Count());
            return trendDays.Select(d => g.GetValueOrDefault(d)).ToArray();
        }
        vm.TrendLabels = trendDays.Select(d => d.ToString("dd-MMM")).ToList();
        vm.Trend = new()
        {
            new("Raised", "navy", Series(r => r.CreatedAt)),
            new("Resolved", "green", Series(r => r.ResolvedAt)),
            new("Closed", "orange", Series(r => r.ClosedAt)),
        };

        // ---- PENDENCY & AGING
        vm.Buckets = Buckets.ToList();
        vm.BucketCounts = new int[Buckets.Length];
        foreach (var r in open) vm.BucketCounts[BucketOf(AgeDays(r))]++;

        var typeCols = TicketTypes.Headline.ToList();
        vm.AgingTypeColumns = typeCols.Select(t => Fmt.Label(t)).Append("Other").ToList();
        vm.AgingByType = Buckets.Select((b, i) =>
        {
            var inBucket = open.Where(r => BucketOf(AgeDays(r)) == i).ToList();
            var cells = typeCols.Select(t => inBucket.Count(r => r.Type == t)).ToList();
            cells.Add(inBucket.Count(r => !typeCols.Contains(r.Type)));
            return new MatrixRow(b.Label, cells.ToArray(), inBucket.Count);
        }).ToList();

        MatrixRow ByKey<TKey>(string label, TKey key, Func<Row, TKey> sel)
        {
            var set = open.Where(r => EqualityComparer<TKey>.Default.Equals(sel(r), key)).ToList();
            var cells = new int[Buckets.Length];
            foreach (var r in set) cells[BucketOf(AgeDays(r))]++;
            return new MatrixRow(label, cells, set.Count);
        }
        vm.AgingByProduct = products.Select(p => ByKey(p.Name, p.Id, r => r.ProductId)).Where(m => m.Total > 0).ToList();
        if (esy)
        {
            vm.AgingByClient = clients.Select(c => ByKey(c.Name, c.Id, r => r.ClientId)).Where(m => m.Total > 0).ToList();
            var asg = users.Select(u => ByKey(u.Value, (int?)u.Key, r => r.AssigneeId)).Where(m => m.Total > 0).ToList();
            var unassigned = ByKey("Unassigned", (int?)null, r => r.AssigneeId);
            if (unassigned.Total > 0) asg.Insert(0, unassigned);
            vm.AgingByAssignee = asg;
        }

        var oldest = open.OrderBy(r => r.CreatedAt).FirstOrDefault();
        vm.AgingKpis = new()
        {
            new("Total Pending", Fmt.Num(open.Count), "All open tickets", "yellow", "open"),
            new("Average Age", open.Count == 0 ? "—" : Fmt.Days(Math.Round(open.Average(AgeDays), 1)), "Open tickets", "blue", "open"),
            new("Oldest Pending", oldest is null ? "—" : Fmt.Days(Math.Round(AgeDays(oldest), 1)), oldest?.Number, "red", "open"),
            new("Pending > 15 days", Fmt.Num(vm.BucketCounts[3] + vm.BucketCounts[4]), "Needs attention", "red", "open", 16, null),
            new("Waiting for Client", Fmt.Num(open.Count(r => r.Status == TicketStatus.WaitingForClient)), "Pending on client", "navy", "waiting"),
        };

        // ---- CLOSURE STATUS
        var met = rows.Count(r => St(r) == SlaState.Met);
        var missed = rows.Count(r => St(r) == SlaState.Missed);
        var withFr = rows.Where(r => r.FirstResponseAt != null).ToList();
        var frOk = withFr.Count(r => r.FirstResponseAt <= r.FirstResponseDue);
        var reopened = rows.Count(r => r.ReopenCount > 0);
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var monthStartUtc = Fmt.ToUtc(monthStart);
        var closedThisMonth = rows.Count(r => r.ClosedAt >= monthStartUtc);
        var resTimes = rows.Where(r => r.ResolvedAt != null).Select(r => (r.ResolvedAt!.Value - r.CreatedAt).TotalMinutes).ToList();
        var frTimes = withFr.Select(r => (r.FirstResponseAt!.Value - r.CreatedAt).TotalMinutes).ToList();
        var completed = resolved + closed;

        vm.ClosureKpis = new()
        {
            new("Closure Rate", Fmt.Pct(Pct(completed, rows.Count - discarded)), "Resolved + closed of valid tickets", "green", "done"),
            new("Closed This Month", Fmt.Num(closedThisMonth), Fmt.Label(monthStart.ToString("MMMM yyyy")), "green", "closed"),
            new("Awaiting Confirmation", Fmt.Num(resolved), "Resolved, not yet closed", "blue", "resolved"),
            new("Avg Resolution Time", resTimes.Count == 0 ? "—" : Fmt.Duration(resTimes.Average()), "Raised → resolved", "navy", "done"),
            new(esy ? "SLA Compliance" : "Resolved Within Target", Fmt.Pct(Pct(met, met + missed)), $"{met} of {met + missed} completed", "green", "done"),
            new("Reopen Rate", Fmt.Pct(Pct(reopened, rows.Count)), $"{reopened} reopened", "red", "reopened"),
            new("Closure Date Revised", Fmt.Pct(Pct(rows.Count(r => r.EcdChanges > 0), rows.Count)), $"{rows.Count(r => r.EcdChanges > 0)} tickets", "orange", "ecdchanged"),
        };
        if (esy)
            vm.ClosureKpis.Add(new("Avg First Response", frTimes.Count == 0 ? "—" : Fmt.Duration(frTimes.Average()), "Raised → first reply", "blue", null));

        vm.ClosureLines = new()
        {
            new("Closed (of Resolved + Closed)", closed, completed, "green", "closed"),
            new("Closure of all valid tickets", completed, rows.Count - discarded, "blue", "done"),
            new(esy ? "Resolved within SLA" : "Resolved within target", met, met + missed, "green", "done"),
            new("Reopened (of all tickets)", reopened, rows.Count, "red", "reopened"),
        };
        if (esy) vm.ClosureLines.Insert(3, new("First response within SLA", frOk, withFr.Count, "blue", null));

        // ---- EXPECTED CLOSURE DATE TRACKING
        var ids = q.Select(t => t.Id);
        var changes = await db.ExpectedDateChanges.AsNoTracking()
            .Include(c => c.Ticket).Include(c => c.ChangedBy)
            .Where(c => ids.Contains(c.TicketId) && c.PreviousDate != null)   // baseline-only rows are not revisions
            .OrderByDescending(c => c.ChangedAt).ToListAsync();
        var revisedTickets = rows.Where(r => r.EcdChanges > 0).ToList();
        var totalRevisions = rows.Sum(r => r.EcdChanges);
        var slipDays = changes.Where(c => c.DaysShift > 0).Sum(c => c.DaysShift);
        var pulledIn = changes.Count(c => c.DaysShift < 0);
        var pastEcd = open.Count(r => r.Ecd != null && r.Ecd < now);
        var multi = rows.Count(r => r.EcdChanges >= 2);

        vm.EcdKpis = new()
        {
            new("Tickets With Revised Date", Fmt.Num(revisedTickets.Count), $"{Fmt.Pct(Pct(revisedTickets.Count, rows.Count))} of all tickets", "orange", "ecdchanged"),
            new("Total Revisions", Fmt.Num(totalRevisions), "Closure-date changes logged", "navy", "ecdchanged"),
            new("Avg Revisions / Ticket", revisedTickets.Count == 0 ? "—" : (totalRevisions / (double)revisedTickets.Count).ToString("0.0"), "Among revised tickets", "blue", "ecdchanged"),
            new("Revised 2+ Times", Fmt.Num(multi), "Repeated slippage", "red", "ecdmulti"),
            new("Total Slippage", slipDays + " d", $"Days pushed out ({pulledIn} pulled in)", "red", "ecdchanged"),
            new("Avg Slip / Revision", changes.Count == 0 ? "—" : Math.Round(changes.Average(c => c.DaysShift), 1) + " d", "Per date change", "yellow", "ecdchanged"),
            new("Open Past Expected Date", Fmt.Num(pastEcd), "Target date already gone", "red", "ecdpast"),
        };
        vm.EcdDistribution = new()
        {
            new("Never revised", rows.Count(r => r.EcdChanges == 0)),
            new("1 revision", rows.Count(r => r.EcdChanges == 1)),
            new("2 revisions", rows.Count(r => r.EcdChanges == 2)),
            new("3+ revisions", rows.Count(r => r.EcdChanges >= 3)),
        };
        vm.EcdGauge = new()
        {
            new("Date held (never revised)", rows.Count(r => r.EcdChanges == 0), "green", null),
            new("Revised once", rows.Count(r => r.EcdChanges == 1), "yellow", "ecdchanged"),
            new("Revised 2+ times", multi, "red", "ecdmulti"),
        };

        var byId = rows.ToDictionary(r => r.Id);
        EcdRow Group(string label, Func<Row, bool> pred) => new(
            label,
            rows.Count(pred),
            rows.Count(r => pred(r) && r.EcdChanges > 0),
            rows.Where(pred).Sum(r => r.EcdChanges),
            changes.Where(c => c.DaysShift > 0 && byId.TryGetValue(c.TicketId, out var r) && pred(r)).Sum(c => c.DaysShift));
        vm.EcdByProduct = products.Select(p => Group(p.Name, r => r.ProductId == p.Id)).Where(g => g.Tickets > 0).ToList();
        if (esy)
        {
            vm.EcdByClient = clients.Select(c => Group(c.Name, r => r.ClientId == c.Id)).Where(g => g.Tickets > 0).ToList();
            vm.EcdByEngineer = users.Select(u => Group(u.Value, r => r.AssigneeId == u.Key)).Where(g => g.Revised > 0).OrderByDescending(g => g.Revisions).ToList();
        }
        vm.RecentEcdChanges = changes.Take(12).ToList();

        // ---- WORK QUEUES
        var uid = me.UserId;
        if (esy)
        {
            vm.Queues = new()
            {
                new("New / Unassigned", Fmt.Num(open.Count(r => r.AssigneeId == null)), "Needs an owner", "red", "unassigned"),
                new("Assigned to Me", Fmt.Num(open.Count(r => r.AssigneeId == uid)), "Your open work", "blue", "mine"),
                new("SLA At Risk", Fmt.Num(atRisk), "≥ 75% of target used", "yellow", "atrisk"),
                new("SLA Breached", Fmt.Num(breached), "Past resolution target", "red", "breached"),
                new("Open P1 / P2", Fmt.Num(open.Count(r => r.Priority <= Priority.P2)), "Critical & high", "red", "p1p2"),
                new("Waiting for Client", Fmt.Num(open.Count(r => r.Status == TicketStatus.WaitingForClient)), "Clock paused", "navy", "waiting"),
                new("Reopened", Fmt.Num(open.Count(r => r.Status == TicketStatus.Reopened)), "Needs re-work", "yellow", "reopened"),
                new("Resolved – Unconfirmed", Fmt.Num(resolved), "Auto-closes soon", "green", "resolved"),
            };
        }
        else
        {
            vm.Queues = new()
            {
                new("Open Tickets", Fmt.Num(open.Count), "With Esyasoft", "yellow", "open"),
                new("Waiting for You", Fmt.Num(open.Count(r => r.Status == TicketStatus.WaitingForClient)), "We need information", "red", "waiting"),
                new("Please Confirm", Fmt.Num(resolved), "Resolved – confirm or reopen", "blue", "resolved"),
                new("Reopened", Fmt.Num(open.Count(r => r.Status == TicketStatus.Reopened)), "Being re-worked", "navy", "reopened"),
                new("Closed This Month", Fmt.Num(closedThisMonth), "Done", "green", "closed"),
            };
        }

        vm.Recent = await q.Include(t => t.Client).Include(t => t.Product).OrderByDescending(t => t.UpdatedAt).Take(8).ToListAsync();
        return vm;
    }
}
