using System.Threading.RateLimiting;
using EsyaTicketing.Data;
using EsyaTicketing.Models;
using EsyaTicketing.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var isDev = builder.Environment.IsDevelopment();

// ------------------------------------------------------------------ data
Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "App_Data"));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/esya-ticketing.db"));

// ------------------------------------------------------------------ identity / security
builder.Services.AddIdentity<ApplicationUser, IdentityRole<int>>(o =>
    {
        o.Password.RequiredLength = 12;
        o.Password.RequireDigit = o.Password.RequireLowercase = o.Password.RequireUppercase = o.Password.RequireNonAlphanumeric = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddClaimsPrincipalFactory<AppClaimsFactory>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.Name = "esya.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = isDev ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromMinutes(30);   // idle timeout
    o.SlidingExpiration = true;
});
// Re-check the security stamp on every request so deactivation / role changes take effect immediately.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero);

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Policies.Esyasoft, p => p.RequireRole(Roles.EsyRoles))
    .AddPolicy(Policies.EsyAdmin, p => p.RequireRole(Roles.EsyAdmin))
    .AddPolicy(Policies.CanCloseTickets, p => p.RequireRole(Roles.ProductOwner, Roles.EsyAdmin))
    .AddPolicy(Policies.ManageUsers, p => p.RequireRole(Roles.EsyAdmin, Roles.ClientAdmin));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

// ------------------------------------------------------------------ MVC
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 300_000_000);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 300_000_000);

// ------------------------------------------------------------------ app services
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddSingleton<IFileScanner, NoOpFileScanner>();
builder.Services.AddSingleton<IFileStore, FileStore>();
builder.Services.AddSingleton<INotifier, LogNotifier>();
builder.Services.AddHostedService<AutoCloseService>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
    await SeedData.InitializeAsync(scope.ServiceProvider, app.Configuration);

if (!isDev)
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/Home/StatusPage", "?code={0}");

// Security headers (no inline scripts anywhere; charts are server-rendered SVG).
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; " +
        "frame-ancestors 'none'; form-action 'self'; base-uri 'self'";
    await next();
});

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Users with a temporary password must set their own before doing anything else.
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true &&
        ctx.User.HasClaim(AppClaims.MustChangePassword, "1") &&
        !ctx.Request.Path.StartsWithSegments("/Account"))
    {
        ctx.Response.Redirect("/Account/ChangePassword");
        return;
    }
    await next();
});

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.Run();
