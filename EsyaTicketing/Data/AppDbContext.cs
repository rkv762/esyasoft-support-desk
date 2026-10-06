using EsyaTicketing.Models;
using EsyaTicketing.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EsyaTicketing.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>
{
    private readonly ICurrentUser _me;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser me) : base(options) => _me = me;

    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductModule> Modules => Set<ProductModule>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> Comments => Set<TicketComment>();
    public DbSet<TicketAttachment> Attachments => Set<TicketAttachment>();
    public DbSet<TicketEvent> Events => Set<TicketEvent>();
    public DbSet<ExpectedDateChange> ExpectedDateChanges => Set<ExpectedDateChange>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    // ---- Tenant isolation inputs for the global query filters (evaluated per query) ----
    // Client-side users: pinned to their own client (fail closed with -1 if they have none).
    // Esyasoft users and background jobs: not scoped.
    private int? ScopeClientId => _me.IsClientSide ? (_me.ClientId ?? -1) : null;
    private bool VaptVisible => _me.IsSystemContext || _me.HasVaptAccess;

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(150);
            e.HasOne(u => u.Client).WithMany(c => c.Users).HasForeignKey(u => u.ClientId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Client>().HasIndex(c => c.Code).IsUnique();
        b.Entity<Product>().HasIndex(p => p.Code).IsUnique();
        b.Entity<SlaPolicy>().HasIndex(p => p.Priority).IsUnique();
        b.Entity<ProductModule>().HasOne(m => m.Product).WithMany(p => p.Modules).HasForeignKey(m => m.ProductId);

        b.Entity<Ticket>(e =>
        {
            e.HasIndex(t => t.TicketNumber).IsUnique();
            e.HasIndex(t => new { t.ClientId, t.Status });
            e.HasIndex(t => t.UpdatedAt);
            e.HasOne(t => t.Client).WithMany().HasForeignKey(t => t.ClientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Product).WithMany().HasForeignKey(t => t.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Module).WithMany().HasForeignKey(t => t.ModuleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Reporter).WithMany().HasForeignKey(t => t.ReporterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Assignee).WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(t => t.Summary).HasMaxLength(150);

            e.HasQueryFilter(t =>
                (ScopeClientId == null || t.ClientId == ScopeClientId) &&
                (!t.IsRestricted || VaptVisible));
        });

        // Child filters repeat the tenant rule AND hide internal notes from client-side users at the data layer.
        b.Entity<TicketComment>(e =>
        {
            e.HasOne(c => c.Ticket).WithMany(t => t.Comments).HasForeignKey(c => c.TicketId);
            e.HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(c =>
                (ScopeClientId == null || (!c.IsInternal && c.Ticket.ClientId == ScopeClientId)) &&
                (!c.Ticket.IsRestricted || VaptVisible));
        });

        b.Entity<TicketAttachment>(e =>
        {
            e.HasOne(a => a.Ticket).WithMany(t => t.Attachments).HasForeignKey(a => a.TicketId);
            e.HasOne(a => a.Comment).WithMany(c => c.Attachments).HasForeignKey(a => a.CommentId).OnDelete(DeleteBehavior.NoAction);
            e.HasQueryFilter(a =>
                (ScopeClientId == null ||
                    (a.Ticket.ClientId == ScopeClientId && (a.Comment == null || !a.Comment.IsInternal))) &&
                (!a.Ticket.IsRestricted || VaptVisible));
        });

        b.Entity<TicketEvent>(e =>
        {
            e.HasOne(x => x.Ticket).WithMany(t => t.Events).HasForeignKey(x => x.TicketId);
            e.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x =>
                (ScopeClientId == null || x.Ticket.ClientId == ScopeClientId) &&
                (!x.Ticket.IsRestricted || VaptVisible));
        });

        b.Entity<ExpectedDateChange>(e =>
        {
            e.HasOne(x => x.Ticket).WithMany(t => t.ExpectedDateChanges).HasForeignKey(x => x.TicketId);
            e.HasOne(x => x.ChangedBy).WithMany().HasForeignKey(x => x.ChangedById).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasQueryFilter(x =>
                (ScopeClientId == null || x.Ticket.ClientId == ScopeClientId) &&
                (!x.Ticket.IsRestricted || VaptVisible));
        });

        b.Entity<AuditLog>().HasIndex(a => a.CreatedAt);
    }
}
