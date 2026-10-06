# PROMPT: Esyasoft Client Support Ticketing Portal

## 1. Role and Objective

You are a senior full-stack architect and engineer. Build a production-grade, multi-tenant **web-based ticketing and issue-tracking portal** for **Esyasoft**, a smart metering / AMI solutions provider.

Esyasoft's **clients (utilities / discoms)** use this portal to log issues, bugs, and requests against Esyasoft software products. **Esyasoft internal teams** see every client's tickets, work on them, change status, and post remarks. Clients see only their own organisation's data.

The portal must be secure, auditable, SLA-aware, and simple enough that a utility operations user can raise a ticket in under 2 minutes.

---

## 2. Products in Scope (Product Master)

Tickets are always raised against one product. Each product has its own modules and a few product-specific fields (section 6.2). Products and modules must be **admin-configurable masters**, seeded with:

| Product | Seed modules (editable) |
|---|---|
| **MDMS** (Meter Data Management System) | Data Acquisition, VEE (Validation/Estimation/Editing), Billing Determinants, Reports, Meter Master, Tariff, Dashboards, Integrations / APIs |
| **HES** (Head End System) | Communication Management, Command Management (On-demand read, Relay connect/disconnect, Param set), Firmware Upgrade (FOTA), Events & Alarms, DCU Management, Meter Onboarding |
| **O&M App** | Asset Management, Maintenance Scheduling, Field Inspections, Outage Management, Reports |
| **WFM App** (Work Force Management) | Work Order Creation, Allocation / Dispatch, Technician Mobile App, Tracking, Closure & Reports |
| **Consumer App** (mobile) | Login/Registration, Consumption View, Bill & Payment, Recharge, Complaints, Notifications |
| **Consumer Web App** | Login/Registration, Consumption View, Bill & Payment, Recharge, Complaints, Profile |
| **VAPT** (Vulnerability Assessment & Penetration Testing) | Web App, Mobile App, API, Infrastructure, Configuration Review, Retest |

---

## 3. User Roles and RBAC

Implement **role-based access control, enforced server-side on every endpoint** (UI hiding is not enough). Roles belong to one of two **user types**: `CLIENT` or `ESYASOFT`.

### 3.1 Roles

**Client side**
- **Client User**: raises tickets, views the dashboard and tickets of their own organisation.
- **Client Admin**: everything a Client User can do, plus managing the client's own users (invite, deactivate) and receiving escalation notifications.

**Esyasoft side**
- **Support Engineer (L1/L2/L3)**: views the dashboard and all assigned or unassigned tickets, changes status, resolves, adds remarks, reassigns within the team.
- **Product Owner / Delivery Manager**: all of the above across their products, plus reassigning, escalating, changing priority/severity, closing, and SLA overrides.
- **Esyasoft Admin**: all of the above plus managing clients, users, roles, products/modules, SLA policies, notification templates, and viewing audit logs.
- **Super Admin**: platform-wide configuration (limited to 1-2 named people).

### 3.2 Permission Matrix (seed this; keep it data-driven so it can be edited without code changes)

| Capability | Client User | Client Admin | Support Engineer | Product Owner | Esy Admin |
|---|:-:|:-:|:-:|:-:|:-:|
| View dashboard (scoped to own client) | ✅ | ✅ | n/a | n/a | n/a |
| View dashboard (all clients, filterable) | ❌ | ❌ | ✅ | ✅ | ✅ |
| Create ticket | ✅ | ✅ | ✅ (on behalf of client) | ✅ | ✅ |
| View own client's tickets | ✅ | ✅ | n/a | n/a | n/a |
| View all clients' tickets | ❌ | ❌ | ✅ | ✅ | ✅ |
| Add public comment / attachment | ✅ (own tickets) | ✅ | ✅ | ✅ | ✅ |
| Add **internal** note (never visible to clients) | ❌ | ❌ | ✅ | ✅ | ✅ |
| Change status / resolve / add resolution remarks | ❌ | ❌ | ✅ | ✅ | ✅ |
| Assign / reassign ticket | ❌ | ❌ | ✅ | ✅ | ✅ |
| Change priority / severity | ❌ | ❌ | ✅ (with reason) | ✅ | ✅ |
| Confirm closure or **reopen** a Resolved ticket | ✅ (own tickets) | ✅ | ❌ | ✅ | ✅ |
| Export reports (CSV/XLSX) | own data only | own data only | ✅ | ✅ | ✅ |
| Manage client users | ❌ | ✅ (own client) | ❌ | ❌ | ✅ |
| Manage clients, products, SLA, masters, templates | ❌ | ❌ | ❌ | ❌ | ✅ |
| View audit log | ❌ | ❌ | ❌ | limited | ✅ |

**Hard rules**
1. **Tenant isolation**: a client user must never see, query, search, export, or guess (via IDs in URLs or the API) another client's data. Enforce with a mandatory `client_id` filter at the data layer (e.g. Postgres Row-Level Security or a query-scoping middleware) plus tests that prove it.
2. Clients **cannot** edit status, assignee, priority, or internal fields. They can only create, comment, attach, confirm closure, and reopen.
3. Internal notes, internal assignee-chat, and SLA internals are **never** returned by any client-facing API.
4. **VAPT tickets are restricted**: visible only to the named client contacts on that VAPT engagement and to Esyasoft users with the `VAPT` product assignment. Attachments are encrypted and downloads are logged.
5. Every ticket created by a client must be visible to Esyasoft immediately (no approval step) and trigger a notification.

---

## 4. Core Functional Requirements

### 4.1 Authentication
- Email + password with strong password policy, **MFA (TOTP)** mandatory for Esyasoft users and optional (admin-enforceable) for clients.
- Optional SSO (OIDC/SAML) for Esyasoft staff via Azure AD / Google Workspace.
- Invite-based onboarding (no public sign-up). Forgot/reset password via expiring single-use link.
- Account lockout after repeated failures, session timeout (idle 30 min, absolute 12 h), secure HTTP-only cookies, device/session list with "log out everywhere".

### 4.2 Ticket Creation (Client + Esyasoft)
A guided form with validation, draft autosave, and drag-and-drop attachments. See field list in section 6.

- Auto-generate ticket ID: `ESY-<CLIENTCODE>-<PRODUCT>-<YYMM>-<4-digit seq>`, e.g. `ESY-TPDDL-HES-2610-0042`.
- Client user's **Client** field is pre-filled and locked.
- **Duplicate detection**: as the user types the summary, suggest similar open tickets from the same client and product.
- Confirmation screen + email with the ticket ID and expected first-response time.

### 4.3 Ticket Lifecycle and Workflow

States: `New` → `Acknowledged` → `In Progress` → `Waiting for Client` → `Resolved` → `Closed`
Side states: `Reopened`, `On Hold (Esyasoft-side dependency)`, `Rejected / Not an Issue`, `Duplicate`, `Cancelled (by client, only while New)`.

Rules:
- Allowed transitions are defined in a **configurable transition table** (from → to, allowed roles, required fields). Reject illegal transitions server-side.
- `Resolved` **requires**: resolution summary (client-visible), root cause category, resolution type (Code fix / Config change / Data fix / Workaround / Training-Query / No fault found), fixed-in version/release (if applicable), and optional internal note.
- `Waiting for Client` requires a public remark asking for the specific information needed and **pauses the SLA clock**.
- A `Resolved` ticket **auto-closes after 5 business days** (configurable) unless the client reopens it. Clients can also confirm closure explicitly.
- Reopen requires a reason, is allowed only within 15 days of resolution (configurable), and returns the ticket to the previous assignee with SLA restarted per policy.
- `Rejected` and `Duplicate` require a reason and (for Duplicate) a link to the parent ticket.

### 4.4 Remarks / Comments
- Threaded timeline combining comments, status changes, assignment changes, and attachments.
- Two comment types: **Public** (visible to client) and **Internal** (Esyasoft only). Clearly distinguished in the UI (different colour and a lock icon). Default for Esyasoft users is Public with a confirmation hint, to prevent accidental leaks in the opposite direction, and a one-click toggle to Internal.
- Rich text (bold, lists, code block, links), @mentions for Esyasoft users, edit within 5 minutes (edit history retained), no hard delete.
- Canned responses / templates for Esyasoft users.

### 4.5 Assignment and Escalation
- Auto-routing rules: Product + Module → default team/queue → round-robin or least-loaded engineer.
- Manual assign/reassign with a reason.
- Escalation levels L1 → L2 → L3 → Manager, triggered manually or automatically on SLA risk/breach.
- "Unassigned" queue highlighted for Esyasoft users.

### 4.6 SLA Management
- Admin-configurable SLA policy per client (and optionally per product) with a **priority matrix**:

| Priority | Definition (example) | First Response | Resolution Target |
|---|---|---|---|
| P1 Critical | Production down / billing data not flowing / security breach | 30 min | 4 h |
| P2 High | Major function degraded, no workaround | 2 h | 1 business day |
| P3 Medium | Function impaired, workaround exists | 4 h | 3 business days |
| P4 Low | Minor / cosmetic / query | 1 business day | 7 business days |

- Support business-hours calendars and holidays per client, plus 24x7 for P1.
- Track **First Response SLA** and **Resolution SLA**, with pause on `Waiting for Client` / `On Hold`.
- Visual indicators: On Track (green), At Risk (≥75% consumed, amber), Breached (red). Warning notifications at 75% and 100%.

### 4.7 Notifications
- Email + in-app (bell icon) for: ticket created, assigned, new public comment, status change, resolved (asks client to confirm), reopened, SLA at-risk/breach, mention.
- Optional webhook/Microsoft Teams/Slack channel integration for Esyasoft P1/P2 tickets.
- Per-user notification preferences; admin-editable email templates with placeholders; email replies to the ticket address can be added as comments (phase 2, structure the code so it can be added).

### 4.8 Attachments
- Images, PDF, log files, XLS/CSV, ZIP, video (limit 25 MB per file, 10 files per upload, admin-configurable).
- Server-side file-type validation (magic bytes, not just extension), **antivirus scan** hook, randomised storage names, private bucket with short-lived signed URLs.

---

## 5. Dashboards

### 5.1 Client Dashboard (Client User / Client Admin: scoped to own organisation)
- KPI cards: Open, In Progress, Waiting for Me (client action), Resolved (awaiting confirmation), Closed this month.
- Charts: tickets by product, by priority, by status; trend of created vs resolved (last 30/90 days).
- "My / Our recent tickets" table, with quick filters.
- A prominent **"Raise a Ticket"** button.
- Average resolution time and SLA compliance % for their tickets (client-safe view).

### 5.2 Esyasoft Dashboard (all clients)
- Global filters: Client, Product, Module, Priority, Status, Assignee, Date range, Environment.
- KPI cards: New/Unassigned, Open, P1/P2 open, Overdue / SLA breached, At risk, Resolved today, Avg first response, Avg resolution time, Reopen rate, SLA compliance %.
- Charts: tickets by client, by product/module, aging buckets (0-2, 3-7, 8-15, 15+ days), engineer workload, trend, top recurring issues/root-cause categories.
- Work queues: "Assigned to me", "Unassigned", "SLA at risk", "Waiting for client", "Reopened".
- Drill-down: clicking any KPI/chart segment opens the pre-filtered ticket list.

### 5.3 Ticket List
Server-side pagination, sort, multi-filter, full-text search (ID, summary, description, comments), saved views, bulk actions (assign, change status: Esyasoft only), column chooser, CSV/XLSX export respecting RBAC.

---

## 6. Data Model (minimum)

### 6.1 Common ticket fields
- `ticket_id`, `client_id`, `product_id`, `module_id`, `environment` (Production / UAT / Staging / Training)
- `ticket_type`: Bug, Incident / Production Issue, Service Request, Enhancement / Change Request, Query / How-to, Data Issue, Security Finding (VAPT)
- `summary` (≤150 chars), `description` (rich text), `steps_to_reproduce`, `expected_result`, `actual_result`
- `severity` (client-chosen impact) and `priority` (Esyasoft-confirmed, can differ), with change history
- `affected_scope` (e.g. number of meters/consumers/users impacted), `date_time_of_occurrence`, `product_version/build`
- `reporter_id`, `reporter_phone`, `cc_emails[]`, `attachments[]`
- `status`, `assignee_id`, `team/queue`, `created_at`, `updated_at`, `first_response_at`, `resolved_at`, `closed_at`, `reopen_count`
- `resolution_summary`, `root_cause_category`, `resolution_type`, `fixed_in_version`
- `sla_policy_id`, `sla_first_response_due`, `sla_resolution_due`, `sla_paused_duration`, `sla_status`
- `parent_ticket_id` (duplicates / linked), `linked_tickets[]`, `tags[]`
- `external_ref` (client's own reference number; optional), `csat_rating` + `csat_comment` (after closure)

### 6.2 Product-specific dynamic fields (render conditionally based on selected product)
- **HES**: DCU ID/serial, meter serial no(s), meter make/model, communication medium (RF Mesh / GPRS / PLC / NB-IoT), command type (on-demand read / relay / param set / FOTA), command ID / transaction ID, error code.
- **MDMS**: billing cycle/month, data type (Load Profile / Billing / Events / Instantaneous), VEE rule involved, meter serial/consumer no., report name / API endpoint.
- **O&M App**: asset ID, location/feeder/DT, maintenance activity ID, app version and device.
- **WFM App**: work order ID, technician ID, work order type, app version, device model + OS, network condition.
- **Consumer App**: consumer / account no., mobile OS + version, device model, app version, screenshot/screen recording recommended.
- **Consumer Web App**: consumer / account no., browser + version, URL/page, screenshot recommended.
- **VAPT**: finding ID, title, affected asset / URL / IP, CVSS v3.1 score + vector, CWE/OWASP category, evidence, remediation recommendation, retest status (Open / Fixed – pending retest / Retest passed / Retest failed / Accepted risk), due date, auditor name.

Store dynamic fields in a schema-driven structure (e.g. JSONB with admin-managed field definitions) so new fields can be added without a code deploy.

### 6.3 Supporting entities
`Client`, `User`, `Role`, `Permission`, `Team`, `Product`, `Module`, `SLAPolicy`, `BusinessCalendar`, `Comment`, `Attachment`, `TicketHistory/AuditEvent` (immutable, append-only), `Notification`, `NotificationTemplate`, `SavedView`, `ApiKey`.

---

## 7. Non-Functional Requirements

**Security (this is a security-conscious vendor; hold the portal to the standard we sell)**
- OWASP ASVS L2 alignment; protection against OWASP Top 10 (injection, XSS, CSRF, IDOR/BOLA, SSRF, mass assignment, insecure file upload).
- Input validation and output encoding everywhere; strict CSP and security headers; rate limiting and bot protection on login/forgot-password/ticket-create.
- Encryption in transit (TLS 1.2+) and at rest; secrets in a vault/env, never in code.
- **Immutable audit trail** of: login/logout, failed logins, ticket CRUD, status/priority/assignee changes, comment edits, attachment upload/download, permission changes, exports. Visible in an admin audit viewer with filters.
- Data privacy: PII minimisation, configurable data-retention policy, ability to anonymise a user.
- Write automated tests for tenant isolation and RBAC (negative tests: client tries to access another client's ticket → 404/403).

**Performance and reliability**
- List/dashboard pages load < 2 s with 100k tickets; indexed search; background jobs (queue) for emails, SLA timers, auto-close, and exports.
- Soft-delete only; daily backups; health-check endpoint; structured logging and error monitoring.

**UX**
- Clean, modern, responsive UI (desktop-first, fully usable on tablets/phones for ticket creation and viewing). Esyasoft-branded, light and dark mode, WCAG 2.1 AA accessible.
- Clear empty states, inline validation, skeleton loaders, keyboard shortcuts for Esyasoft agents (e.g. `c` comment, `a` assign).
- Timezone-aware (store UTC, display in user's timezone, default IST), date format configurable.

**Extensibility**
- REST API (OpenAPI/Swagger documented) with API keys/OAuth for integration (e.g. clients' ITSM tools or Esyasoft's Jira/Azure DevOps), and outbound webhooks for ticket events.
- Optional Phase 2 hooks: email-to-ticket, Jira/Azure DevOps sync, knowledge base / FAQ with deflection suggestions, CSAT surveys, multi-language (English + Hindi).

---

## 8. Admin Console (Esyasoft Admin)
- Client management (name, code, logo, contract/SLA plan, products subscribed, status, allowed email domains).
- User management (create/invite/deactivate, role, team, product assignment, reset MFA).
- Master data: products, modules, ticket types, root-cause categories, resolution types, priorities, statuses and transition rules, dynamic field definitions.
- SLA policies and business calendars.
- Routing rules and escalation matrix.
- Notification templates and channels.
- Audit log viewer and system settings (file limits, auto-close days, reopen window, password policy).

---

## 9. Recommended Tech Stack (adjust if you justify a better choice)
- **Frontend**: Next.js (App Router) + TypeScript + Tailwind CSS + shadcn/ui; TanStack Table/Query; Recharts for dashboards.
- **Backend**: Next.js route handlers or NestJS; Zod for validation; REST + OpenAPI.
- **Database**: PostgreSQL (with Row-Level Security) + Prisma/Drizzle migrations; Redis + BullMQ for queues/timers.
- **Auth**: Auth.js / Keycloak / Auth0 with TOTP MFA and OIDC SSO.
- **Storage**: S3-compatible private bucket (signed URLs) + ClamAV scan.
- **Email**: SMTP/SES/Resend with templated emails.
- **Search**: Postgres full-text (upgradeable to OpenSearch).
- **DevOps**: Docker, CI pipeline (lint, type-check, unit, integration, e2e with Playwright), environment-based config, deployable to cloud or on-prem.

---

## 10. Deliverables
1. Working application with all features above (Phase 1 = sections 3 to 8, excluding items explicitly marked Phase 2).
2. Database schema + migrations + **seed data**: the 7 products and modules, roles and permission matrix, 2 demo clients (e.g. "Demo Discom A", "Demo Discom B"), 1 user of each role, 30+ realistic sample tickets across all products/priorities/statuses (use realistic AMI scenarios such as "Relay disconnect command failed for DCU", "Billing determinants missing for cycle", "WFM work order not syncing", "Consumer app OTP not received", "Reflected XSS on login page").
3. Automated tests, especially RBAC and tenant-isolation tests.
4. README with setup, environment variables, architecture diagram, role/permission matrix, and the state-transition diagram.
5. OpenAPI spec and a short Admin + End-user guide.

## 11. Acceptance Criteria (must demonstrably pass)
1. Client User from Discom A logs in, sees **only** the dashboard and ticket creation/list for Discom A; there are no Esyasoft-only controls in the UI or API responses.
2. Direct URL/API access to a Discom B ticket returns 403/404 and is logged.
3. A ticket created by the client **appears instantly** on the Esyasoft dashboard and in the Unassigned queue, and the Esyasoft team receives a notification.
4. An Esyasoft Support Engineer can assign, change status through the allowed transitions, post public and internal remarks; the client sees only public ones.
5. Resolving without resolution summary/root cause is blocked; "Waiting for Client" pauses the SLA; SLA indicators and breach notifications work.
6. The client can confirm closure or reopen with a reason; auto-close fires after the configured period.
7. Product-specific fields show/hide correctly for each of the 7 products; VAPT tickets are visible only to authorised users.
8. Every state change and permission-relevant action appears in the audit log; export respects RBAC.
9. The application passes a basic self-run security checklist (no IDOR, XSS, CSRF, or unrestricted upload issues).

## 12. Working Instructions
- Start with a short architecture and data-model summary, then build incrementally: auth + RBAC + tenant isolation → ticket CRUD + workflow → comments/attachments → SLA + notifications → dashboards → admin console → hardening and tests.
- If a requirement is ambiguous, choose the most secure and conventional ITSM behaviour, state the assumption briefly, and keep it configurable.
- Do not hard-code client names, roles, SLA values, or statuses; they must come from configuration/seed data.
- Show me the running app and the test results at the end, and list anything left out or deferred to Phase 2.
