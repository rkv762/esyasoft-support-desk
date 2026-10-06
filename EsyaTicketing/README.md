# Esyasoft Support Desk

Client ticketing portal for MDMS, HES, O&M App, WFM App, Consumer App, Consumer Web App and VAPT.
ASP.NET Core 10 MVC (C#), EF Core + SQLite, ASP.NET Core Identity. Server-rendered, no JavaScript framework; charts are inline SVG.

## Run

```bash
export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"   # only if the SDK was installed to ~/.dotnet
cd EsyaTicketing
dotnet run --urls http://localhost:5080
```

Open http://localhost:5080. On first start in Development the database (`App_Data/esya-ticketing.db`) is created and filled with
2 demo clients, 8 users, and ~42 sample tickets. Demo accounts (all use the password in `appsettings.Development.json` → `Seed:DemoPassword`):

| Role | Email |
|---|---|
| Esyasoft Admin | admin@esyasoft.test |
| Product Owner | owner@esyasoft.test |
| Support Engineer | support1@esyasoft.test, support2@esyasoft.test (support2 has VAPT access) |
| Client Admin (Discom A / B) | admin@demo-discom-a.test, admin@demo-discom-b.test |
| Client User (Discom A / B) | user@demo-discom-a.test, user@demo-discom-b.test |

To reset the demo data, stop the app and delete the `App_Data` folder.

## Production start-up

Set `ASPNETCORE_ENVIRONMENT=Production`, leave `Seed:DemoData` false, and provide the first admin through environment variables
`Seed__AdminEmail` and `Seed__AdminPassword` (the admin must change the password at first sign-in). Change the connection string to
SQL Server / PostgreSQL by swapping the EF provider in `Program.cs`, and replace `LogNotifier` with a real email sender.

## What is where

| Area | Files |
|---|---|
| Roles, policies, entities | `Models/Domain.cs` |
| Tenant isolation + internal-note hiding (global query filters) | `Data/AppDbContext.cs` |
| Workflow, SLA maths | `Services/Sla.cs`, `Services/TicketService.cs` |
| Dashboard KPIs (aging, closure, Bug/Issue/New Dev/CR) | `Services/DashboardService.cs`, `Views/Home/Index.cshtml` |
| Product-specific form fields | `Services/ProductFieldCatalog.cs` |
| Uploads (type/size/signature checks, malware-scan hook) | `Services/Infrastructure.cs` |
| Admin console | `Controllers/AdminController.cs`, `Views/Admin/*` |
| Styling (top bar, tabs, cards, pills) | `wwwroot/css/site.css` |

## Known gaps (planned next)

- MFA (TOTP) and SSO for Esyasoft staff; forgot-password by email (admins reset passwords today).
- Real email / Teams notifications (currently written to the application log).
- SLA uses calendar minutes; business-hour calendars and holidays are not implemented yet.
- EF `EnsureCreated` is used instead of migrations; add migrations before the first production deploy.
- Plain-text comments (no rich-text editor); email-to-ticket, Jira sync and CSAT surveys are Phase 2.
