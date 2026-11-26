using Abag.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Abag.Data;

public class AbagDbContext : IdentityDbContext<ApplicationUser>
{
    public AbagDbContext(DbContextOptions<AbagDbContext> options) : base(options) { }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<TicketActivity> TicketActivities => Set<TicketActivity>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Technician> Technicians => Set<Technician>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Category>(e =>
        {
            e.HasIndex(c => c.Name).IsUnique();
        });

        b.Entity<Ticket>(e =>
        {
            e.HasOne(t => t.Category).WithMany(c => c.Tickets)
                .HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Requester).WithMany()
                .HasForeignKey(t => t.RequesterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.AssignedTechnician).WithMany()
                .HasForeignKey(t => t.AssignedTechnicianId).OnDelete(DeleteBehavior.Restrict);

            e.Property(t => t.Version).IsConcurrencyToken();
            e.Ignore(t => t.IsActive);

            // Columns used for searching, filtering and sorting (SRS 5.1 Scalability)
            e.HasIndex(t => t.Status);
            e.HasIndex(t => t.Priority);
            e.HasIndex(t => t.CreatedAt);
            e.HasIndex(t => t.UpdatedAt);
        });

        b.Entity<TicketComment>(e =>
        {
            e.HasOne(c => c.Ticket).WithMany(t => t.Comments)
                .HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Author).WithMany()
                .HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TicketActivity>(e =>
        {
            e.HasOne(a => a.Ticket).WithMany(t => t.Activities)
                .HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Actor).WithMany()
                .HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => a.CreatedAt);
        });

        b.Entity<Notification>(e =>
        {
            e.HasOne(n => n.User).WithMany()
                .HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(n => n.Ticket).WithMany()
                .HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(n => new { n.UserId, n.IsRead });
        });

        b.Entity<Technician>(e =>
        {
            // One technician record per user account.
            e.HasIndex(t => t.UserId).IsUnique();
            e.HasOne(t => t.User).WithOne()
                .HasForeignKey<Technician>(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(t => t.Specialization).WithMany()
                .HasForeignKey(t => t.SpecializationId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ContactMessage>(e =>
        {
            e.HasIndex(m => m.CreatedAt);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.CreatedAt);
        });

        // All dates are stored in UTC. Mark them as UTC when read back so
        // ToLocalTime() works the same on every database provider.
        var utc = new ValueConverter<DateTime, DateTime>(
            v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var utcNullable = new ValueConverter<DateTime?, DateTime?>(
            v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var prop in entity.GetProperties())
            {
                if (prop.ClrType == typeof(DateTime)) prop.SetValueConverter(utc);
                else if (prop.ClrType == typeof(DateTime?)) prop.SetValueConverter(utcNullable);
            }
        }
    }
}
