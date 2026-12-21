using CalendarService.Models;
using Microsoft.EntityFrameworkCore;

namespace CalendarService.Data;

public class CalendarDbContext : DbContext
{
    public CalendarDbContext(DbContextOptions<CalendarDbContext> options) : base(options)
    {
    }

    public DbSet<CalendarEvent> Events => Set<CalendarEvent>();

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
        });
    }
}
