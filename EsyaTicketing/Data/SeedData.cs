using EsyaTicketing.Models;
using EsyaTicketing.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Data;

public static class SeedData
{
    private record Scenario(string Product, string Module, TicketType Type, Severity Severity, string Summary, string Description);

    public static async Task InitializeAsync(IServiceProvider sp, IConfiguration cfg)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Seed");
        await db.Database.EnsureCreatedAsync();

        var roles = sp.GetRequiredService<RoleManager<IdentityRole<int>>>();
        foreach (var r in Roles.All)
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole<int>(r));

        if (!await db.Products.AnyAsync()) SeedProducts(db);
        if (!await db.SlaPolicies.AnyAsync())
        {
            db.SlaPolicies.AddRange(
                new SlaPolicy { Priority = Priority.P1, FirstResponseMinutes = 30, ResolutionMinutes = 4 * 60 },
                new SlaPolicy { Priority = Priority.P2, FirstResponseMinutes = 2 * 60, ResolutionMinutes = 24 * 60 },
                new SlaPolicy { Priority = Priority.P3, FirstResponseMinutes = 4 * 60, ResolutionMinutes = 3 * 24 * 60 },
                new SlaPolicy { Priority = Priority.P4, FirstResponseMinutes = 24 * 60, ResolutionMinutes = 7 * 24 * 60 });
        }
        await db.SaveChangesAsync();

        if (await db.Users.AnyAsync()) return;

        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if (cfg.GetValue<bool>("Seed:DemoData"))
        {
            var pw = cfg["Seed:DemoPassword"] ?? throw new InvalidOperationException("Seed:DemoPassword is not configured.");
            await SeedDemoAsync(db, users, pw);
            log.LogInformation("Demo data created. See Seed section of appsettings.Development.json for the logins.");
        }
        else if (cfg["Seed:AdminEmail"] is { Length: > 0 } email && cfg["Seed:AdminPassword"] is { Length: > 0 } pass)
        {
            var admin = await CreateUser(users, email, "Platform Admin", Roles.EsyAdmin, UserType.Esyasoft, null, pass, vapt: true, mustChange: true);
            log.LogInformation("Initial admin {Email} created; password change required at first sign-in.", admin.Email);
        }
        else
        {
            log.LogWarning("No users exist. Set Seed:AdminEmail and Seed:AdminPassword (environment variables) for first start-up.");
        }
    }

    private static void SeedProducts(AppDbContext db)
    {
        Product P(string code, string name, string desc, params string[] modules) => new()
        {
            Code = code, Name = name, Description = desc,
            Modules = modules.Select(m => new ProductModule { Name = m }).ToList()
        };
        db.Products.AddRange(
            P("MDMS", "MDMS", "Meter Data Management System", "Data Acquisition", "VEE (Validation, Estimation, Editing)", "Billing Determinants", "Reports", "Meter Master", "Tariff", "Dashboards", "Integrations / APIs"),
            P("HES", "HES", "Head End System", "Communication Management", "Command Management", "Firmware Upgrade (FOTA)", "Events & Alarms", "DCU Management", "Meter Onboarding"),
            P("OM", "O&M App", "Operations & Maintenance App", "Asset Management", "Maintenance Scheduling", "Field Inspections", "Outage Management", "Reports"),
            P("WFM", "WFM App", "Work Force Management App", "Work Order Creation", "Allocation / Dispatch", "Technician Mobile App", "Tracking", "Closure & Reports"),
            P("CAPP", "Consumer App", "Consumer mobile application", "Login / Registration", "Consumption View", "Bill & Payment", "Recharge", "Complaints", "Notifications"),
            P("CWEB", "Consumer Web App", "Consumer web portal", "Login / Registration", "Consumption View", "Bill & Payment", "Recharge", "Complaints", "Profile"),
            P("VAPT", "VAPT", "Vulnerability Assessment & Penetration Testing", "Web App", "Mobile App", "API", "Infrastructure", "Configuration Review", "Retest"));
    }

    private static async Task<ApplicationUser> CreateUser(
        UserManager<ApplicationUser> um, string email, string name, string role, UserType type, int? clientId,
        string password, bool vapt = false, bool mustChange = false)
    {
        var u = new ApplicationUser
        {
            UserName = email, Email = email, EmailConfirmed = true, FullName = name, UserType = type, ClientId = clientId,
            CanAccessVapt = vapt, MustChangePassword = mustChange, IsActive = true
        };
        var r = await um.CreateAsync(u, password);
        if (!r.Succeeded) throw new InvalidOperationException("Seed user failed: " + string.Join("; ", r.Errors.Select(e => e.Description)));
        await um.AddToRoleAsync(u, role);
        return u;
    }

    // ------------------------------------------------------------------ demo data
    private static async Task SeedDemoAsync(AppDbContext db, UserManager<ApplicationUser> um, string pw)
    {
        var a = new Client { Name = "Demo Discom A", Code = "DDA", ContactEmail = "ops@demo-discom-a.test" };
        var b = new Client { Name = "Demo Discom B", Code = "DDB", ContactEmail = "ops@demo-discom-b.test" };
        db.Clients.AddRange(a, b);
        await db.SaveChangesAsync();

        var support1 = await CreateUser(um, "support1@esyasoft.test", "Anita Rao", Roles.SupportEngineer, UserType.Esyasoft, null, pw, vapt: false);
        var support2 = await CreateUser(um, "support2@esyasoft.test", "Vikram Shah", Roles.SupportEngineer, UserType.Esyasoft, null, pw, vapt: true);
        var owner = await CreateUser(um, "owner@esyasoft.test", "Meera Nair", Roles.ProductOwner, UserType.Esyasoft, null, pw, vapt: true);
        await CreateUser(um, "admin@esyasoft.test", "Esyasoft Admin", Roles.EsyAdmin, UserType.Esyasoft, null, pw, vapt: true);

        var aAdmin = await CreateUser(um, "admin@demo-discom-a.test", "Rakesh Kumar", Roles.ClientAdmin, UserType.Client, a.Id, pw, vapt: true);
        var aUser = await CreateUser(um, "user@demo-discom-a.test", "Sunita Verma", Roles.ClientUser, UserType.Client, a.Id, pw);
        var bAdmin = await CreateUser(um, "admin@demo-discom-b.test", "Pooja Mehta", Roles.ClientAdmin, UserType.Client, b.Id, pw, vapt: true);
        var bUser = await CreateUser(um, "user@demo-discom-b.test", "Imran Khan", Roles.ClientUser, UserType.Client, b.Id, pw);

        var products = await db.Products.Include(p => p.Modules).ToDictionaryAsync(p => p.Code);
        var policies = await db.SlaPolicies.ToDictionaryAsync(p => p.Priority);
        var engineers = new[] { support1, support2, owner };

        var scenarios = new List<Scenario>
        {
            new("HES", "Command Management", TicketType.Issue, Severity.High, "Relay disconnect command failed for DCU group", "Bulk relay disconnect for 120 meters on one DCU returns 'timeout' for most meters since morning."),
            new("HES", "Firmware Upgrade (FOTA)", TicketType.Bug, Severity.High, "FOTA stuck at 60% for 340 meters", "Firmware upgrade job shows 60% for more than 6 hours with no retries triggered."),
            new("HES", "Communication Management", TicketType.Issue, Severity.Critical, "Meters not communicating since last night on RF mesh", "About 4,000 meters in the Zone-3 feeder cluster show last communication yesterday 21:40."),
            new("HES", "Command Management", TicketType.Query, Severity.Low, "How to bulk-schedule meter reads for a feeder?", "We need a daily 06:00 on-demand read for all HT consumers on a feeder. Is there a scheduler option?"),
            new("MDMS", "Billing Determinants", TicketType.DataIssue, Severity.Critical, "Billing determinants missing for cycle 09-2026", "Billing determinants for 12,400 consumers are blank in the export for the September cycle."),
            new("MDMS", "VEE (Validation, Estimation, Editing)", TicketType.Bug, Severity.High, "VEE rule rejecting valid load profile blocks", "Rule VEE-07 marks valid 15-minute blocks as spikes for 3-phase meters."),
            new("MDMS", "Reports", TicketType.Bug, Severity.Medium, "Monthly consumption report export fails with timeout", "Excel export for a full circle times out after 2 minutes."),
            new("MDMS", "Tariff", TicketType.NewDevelopment, Severity.Low, "New tariff slab for EV charging stations", "Regulator has notified a ToD tariff for EV charging; we need it configured with new slab logic."),
            new("MDMS", "VEE (Validation, Estimation, Editing)", TicketType.ChangeRequest, Severity.Medium, "Change estimation window from 7 to 15 days", "Operations want VEE estimation to look back 15 days instead of 7 for missing blocks."),
            new("OM", "Field Inspections", TicketType.Bug, Severity.Medium, "Inspection form not saving photos on Android 13", "Photos attached during DT inspection disappear after submit."),
            new("OM", "Outage Management", TicketType.Issue, Severity.High, "Outage ticket auto-close not triggered after restoration", "Restoration is received from SCADA but outage tickets stay open."),
            new("OM", "Asset Management", TicketType.NewDevelopment, Severity.Low, "Add transformer oil-test history to asset page", "Maintenance team needs oil-test results visible on the DT asset page."),
            new("WFM", "Technician Mobile App", TicketType.Issue, Severity.High, "Work order not syncing to technician mobile app", "Newly allocated work orders do not appear on the technician's phone until app restart."),
            new("WFM", "Allocation / Dispatch", TicketType.Bug, Severity.Low, "Dispatch screen shows duplicate technicians", "Same technician appears twice in the allocation list after shift change."),
            new("WFM", "Closure & Reports", TicketType.ChangeRequest, Severity.Medium, "Add meter serial to closure report PDF", "The closure PDF should print the replaced and new meter serial numbers."),
            new("CAPP", "Login / Registration", TicketType.Issue, Severity.High, "OTP not received on login for some mobile operators", "Consumers on one operator report no OTP for the last two days."),
            new("CAPP", "Recharge", TicketType.Issue, Severity.Critical, "Recharge payment successful but balance not updated", "Payment gateway confirms success, but the consumer balance is not credited for ~200 recharges."),
            new("CAPP", "Bill & Payment", TicketType.Bug, Severity.Medium, "Bill PDF download opens a blank page", "Tapping 'Download bill' opens a blank screen on iOS 17."),
            new("CWEB", "Consumption View", TicketType.Bug, Severity.Medium, "Consumption graph shows previous month data", "Graph for the current month displays last month's readings."),
            new("CWEB", "Profile", TicketType.Bug, Severity.Low, "Profile update rejects valid mobile number", "Numbers starting with 6 are rejected as invalid."),
            new("CWEB", "Complaints", TicketType.NewDevelopment, Severity.Low, "Allow consumers to attach photos to complaints", "Consumers want to attach a photo of a damaged meter box."),
            new("VAPT", "Web App", TicketType.SecurityFinding, Severity.High, "Reflected XSS on login page 'error' parameter", "The error query parameter is rendered without encoding on the login page."),
            new("VAPT", "API", TicketType.SecurityFinding, Severity.Medium, "Missing rate limiting on OTP endpoint", "The OTP request endpoint allows unlimited requests per number."),
            new("VAPT", "Infrastructure", TicketType.SecurityFinding, Severity.Medium, "TLS 1.0 enabled on legacy gateway", "The legacy gateway still negotiates TLS 1.0 and weak ciphers."),
        };

        var rng = new Random(42);
        var statuses = new[]
        {
            TicketStatus.New, TicketStatus.Acknowledged, TicketStatus.InProgress, TicketStatus.InProgress, TicketStatus.WaitingForClient,
            TicketStatus.OnHold, TicketStatus.Resolved, TicketStatus.Resolved, TicketStatus.Closed, TicketStatus.Closed, TicketStatus.Closed,
            TicketStatus.Reopened, TicketStatus.Rejected
        };
        var seq = new Dictionary<string, int>();
        var now = DateTime.UtcNow;

        for (var i = 0; i < 42; i++)
        {
            var sc = scenarios[i % scenarios.Count];
            var client = i % 2 == 0 ? a : b;
            var product = products[sc.Product];
            var module = product.Modules.FirstOrDefault(m => m.Name == sc.Module);
            var status = statuses[rng.Next(statuses.Length)];
            var restricted = sc.Product == ProductCodes.Vapt;

            var reporter = restricted
                ? (client == a ? aAdmin : bAdmin)
                : (rng.Next(3) == 0 ? (client == a ? aAdmin : bAdmin) : (client == a ? aUser : bUser));

            // Open tickets are recent; finished ones can be older - gives a realistic ageing profile.
            var ageHours = status.IsOpen() ? rng.Next(2, 24 * 22) : rng.Next(24 * 3, 24 * 50);
            if (status == TicketStatus.New) ageHours = rng.Next(1, 24 * 3);
            var created = now.AddHours(-ageHours);

            var priority = Sla.PriorityFor(sc.Severity);
            var t = new Ticket
            {
                ClientId = client.Id, ProductId = product.Id, ModuleId = module?.Id,
                Environment = rng.Next(5) == 0 ? TicketEnvironment.UAT : TicketEnvironment.Production,
                Type = sc.Type, Summary = sc.Summary, Description = sc.Description, Severity = sc.Severity, Priority = priority,
                IsRestricted = restricted, ReporterId = reporter.Id, Status = status, CreatedAt = created, UpdatedAt = created,
                SlaStartAt = created, AffectedScope = rng.Next(2) == 0 ? $"{rng.Next(5, 5000)} meters" : null
            };
            Sla.Apply(t, policies[priority]);

            t.ExpectedClosureDate = t.OriginalExpectedClosureDate = Fmt.EndOfDayUtc(t.ResolutionDue);

            var assignee = status == TicketStatus.New ? null : (restricted ? engineers[1 + rng.Next(2)] : engineers[rng.Next(engineers.Length)]);
            t.AssigneeId = assignee?.Id;

            var prefix = $"ESY-{client.Code}-{product.Code}-{Fmt.ToLocal(created):yyMM}-";
            seq[prefix] = seq.GetValueOrDefault(prefix) + 1;
            t.TicketNumber = prefix + seq[prefix].ToString("D4");

            t.Events.Add(new TicketEvent { ActorId = reporter.Id, EventType = "Created", CreatedAt = created, Detail = $"Ticket raised ({Fmt.Label(t.Type)}, {Fmt.Pri(priority)})." });

            if (status != TicketStatus.New)
            {
                t.FirstResponseAt = created.AddMinutes(rng.Next(10, 180));
                t.UpdatedAt = t.FirstResponseAt.Value;
                t.Events.Add(new TicketEvent { ActorId = assignee!.Id, EventType = "Assigned", CreatedAt = t.FirstResponseAt.Value, Detail = $"Ticket assigned to {assignee.FullName}." });
                t.Comments.Add(new TicketComment { AuthorId = assignee.Id, CreatedAt = t.FirstResponseAt.Value, Body = "Thanks for reporting. We have picked this up and are investigating." });
                t.Comments.Add(new TicketComment { AuthorId = assignee.Id, IsInternal = true, CreatedAt = t.FirstResponseAt.Value.AddMinutes(5), Body = "Checked logs, looks related to last week's patch. Raising with dev." });
            }

            switch (status)
            {
                case TicketStatus.WaitingForClient:
                    t.PausedAt = t.UpdatedAt.AddHours(2);
                    t.Comments.Add(new TicketComment { AuthorId = assignee!.Id, CreatedAt = t.PausedAt.Value, Body = "Please share the affected meter serial numbers and a screenshot of the error." });
                    t.Events.Add(new TicketEvent { ActorId = assignee.Id, EventType = "StatusChanged", CreatedAt = t.PausedAt.Value, Detail = "Status changed from In Progress to Waiting for Client." });
                    break;
                case TicketStatus.OnHold:
                    t.PausedAt = t.UpdatedAt.AddHours(3);
                    break;
                case TicketStatus.Resolved or TicketStatus.Closed:
                    t.ResolvedAt = created.AddHours(rng.Next(3, Math.Max(6, ageHours - 1)));
                    t.ResolutionSummary = sc.Type is TicketType.NewDevelopment or TicketType.ChangeRequest
                        ? "Delivered and deployed to production as per the agreed scope."
                        : "Root cause identified and fixed; verified with the client.";
                    t.RootCause = sc.Type is TicketType.NewDevelopment or TicketType.ChangeRequest ? RootCause.Design : (RootCause)rng.Next(0, 4);
                    t.ResolutionType = sc.Type is TicketType.NewDevelopment or TicketType.ChangeRequest ? ResolutionType.DeliveredAsRequested : (ResolutionType)rng.Next(0, 4);
                    t.UpdatedAt = t.ResolvedAt.Value;
                    t.Events.Add(new TicketEvent { ActorId = assignee!.Id, EventType = "StatusChanged", CreatedAt = t.ResolvedAt.Value, Detail = "Status changed from In Progress to Resolved." });
                    if (status == TicketStatus.Closed)
                    {
                        t.ClosedAt = t.ResolvedAt.Value.AddDays(rng.Next(1, 5));
                        if (t.ClosedAt > now) t.ClosedAt = now;
                        t.UpdatedAt = t.ClosedAt.Value;
                        t.Events.Add(new TicketEvent { ActorId = reporter.Id, EventType = "Closed", CreatedAt = t.ClosedAt.Value, Detail = "Closure confirmed by client." });
                    }
                    break;
                case TicketStatus.Reopened:
                    t.ReopenCount = 1;
                    t.SlaStartAt = created.AddHours(Math.Min(ageHours - 1, 48));
                    Sla.Recalc(t);
                    t.Events.Add(new TicketEvent { ActorId = reporter.Id, EventType = "Reopened", CreatedAt = t.SlaStartAt, Detail = "Ticket reopened." });
                    t.UpdatedAt = t.SlaStartAt;
                    break;
                case TicketStatus.Rejected:
                    t.Comments.Add(new TicketComment { AuthorId = assignee!.Id, CreatedAt = t.UpdatedAt.AddHours(1), Body = "Working as designed; see configuration guide section 4." });
                    t.Events.Add(new TicketEvent { ActorId = assignee.Id, EventType = "StatusChanged", CreatedAt = t.UpdatedAt.AddHours(1), Detail = "Status changed from In Progress to Rejected." });
                    break;
            }

            // Some tickets slip: simulate 1-3 logged revisions of the expected closure date.
            if (status != TicketStatus.New && rng.Next(100) < 50)
            {
                var reasons = new[]
                {
                    "Awaiting client UAT sign-off", "Vendor patch delayed", "Root cause needs deeper analysis",
                    "Dependent release moved", "Client change freeze", "Resource constraint", "Additional scope identified"
                };
                var revisions = 1 + rng.Next(3);
                for (var r = 0; r < revisions; r++)
                {
                    var prev = t.ExpectedClosureDate!.Value;
                    var shift = rng.Next(100) < 12 ? -1 : rng.Next(2, 10);
                    var next = Fmt.EndOfLocalDayUtc(Fmt.ToLocal(prev).Date.AddDays(shift));
                    var when = created.AddHours(Math.Max(1, Math.Min(ageHours - 1, 8 * (r + 1) + rng.Next(0, 10))));
                    t.ExpectedDateChanges.Add(new ExpectedDateChange
                    {
                        PreviousDate = prev, NewDate = next, DaysShift = Fmt.DaysBetween(prev, next),
                        Reason = reasons[rng.Next(reasons.Length)], ChangedById = assignee!.Id, ChangedAt = when
                    });
                    t.Events.Add(new TicketEvent
                    {
                        ActorId = assignee.Id, EventType = "ExpectedDateChanged", CreatedAt = when,
                        Detail = $"Expected closure date changed from {Fmt.D(prev)} to {Fmt.D(next)} ({(shift >= 0 ? "+" : "")}{shift} days)."
                    });
                    t.ExpectedClosureDate = next;
                    t.EcdChangeCount++;
                }
            }

            db.Tickets.Add(t);
        }
        await db.SaveChangesAsync();
    }
}
