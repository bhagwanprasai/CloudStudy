using CalendarService.Models;
using Microsoft.EntityFrameworkCore;

namespace CalendarService.Data;

public class CalendarDbContext : DbContext
{
    public CalendarDbContext(DbContextOptions<CalendarDbContext> options) : base(options)
    {
    }

    public DbSet<CalendarEvent> Events => Set<CalendarEvent>();
    public DbSet<ExternalConnection> ExternalConnections => Set<ExternalConnection>();
    public DbSet<FeedToken> FeedTokens => Set<FeedToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CalendarEvent>(b =>
        {
            b.Property(e => e.UserId).IsRequired();
            b.Property(e => e.Title).HasMaxLength(200).IsRequired();
            b.Property(e => e.Description).HasMaxLength(4000);
            b.Property(e => e.Location).HasMaxLength(200);
            b.Property(e => e.Color).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.Recurrence).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.Source).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.TaskStatus).HasMaxLength(20);
            b.Property(e => e.TaskPriority).HasMaxLength(20);
            b.Property(e => e.SourceKind).HasMaxLength(30);

            b.HasIndex(e => new { e.UserId, e.Start, e.End });
            // One calendar entry per task
            b.HasIndex(e => e.TaskId).IsUnique().HasFilter("\"TaskId\" IS NOT NULL");
            // One calendar entry per (module kind, source entity)
            b.HasIndex(e => new { e.SourceKind, e.SourceId }).IsUnique()
                .HasFilter("\"SourceKind\" IS NOT NULL AND \"SourceId\" IS NOT NULL");
            b.Property(e => e.ExternalId).HasMaxLength(300);
            b.Property(e => e.ExternalProvider).HasMaxLength(30);
            b.Property(e => e.ExternalCalendarId).HasMaxLength(300);
            // One local row per remote event per provider
            b.HasIndex(e => new { e.ExternalProvider, e.ExternalId }).IsUnique()
                .HasFilter("\"ExternalProvider\" IS NOT NULL AND \"ExternalId\" IS NOT NULL");
        });

        modelBuilder.Entity<ExternalConnection>(b =>
        {
            b.Property(c => c.UserId).IsRequired();
            b.Property(c => c.Provider).HasMaxLength(30).IsRequired();
            b.Property(c => c.AccountEmail).HasMaxLength(254);
            b.Property(c => c.CalendarId).HasMaxLength(300);
            b.Property(c => c.CalendarName).HasMaxLength(200);
            b.Property(c => c.ServerUrl).HasMaxLength(1000);
            b.Property(c => c.Username).HasMaxLength(300);
            b.HasIndex(c => new { c.UserId, c.Provider }).IsUnique();
        });

        modelBuilder.Entity<FeedToken>(b =>
        {
            b.Property(f => f.UserId).IsRequired();
            b.Property(f => f.TokenHash).HasMaxLength(128).IsRequired();
            b.HasIndex(f => f.UserId).IsUnique();
            b.HasIndex(f => f.TokenHash).IsUnique();
        });
    }
}
