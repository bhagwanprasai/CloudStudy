using Microsoft.EntityFrameworkCore;
using PomodoroService.Models;

namespace PomodoroService.Data;

public class PomodoroDbContext : DbContext
{
    public PomodoroDbContext(DbContextOptions<PomodoroDbContext> options) : base(options)
    {
    }

    public DbSet<PomodoroSession> Sessions => Set<PomodoroSession>();
    public DbSet<PomodoroSettings> Settings => Set<PomodoroSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PomodoroSession>(b =>
        {
            b.Property(s => s.UserId).IsRequired();
            b.Property(s => s.Type).HasConversion<string>().HasMaxLength(20);
            b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(s => s.TaskTitle).HasMaxLength(200);
            b.Property(s => s.Note).HasMaxLength(1000);
            b.Ignore(s => s.IsActive);

            b.HasIndex(s => new { s.UserId, s.StartedAt });
            b.HasIndex(s => s.Status);
            // At most one running/paused session per user, enforced by the database
            b.HasIndex(s => s.UserId)
                .IsUnique()
                .HasFilter("\"Status\" IN ('Running', 'Paused')")
                .HasDatabaseName("IX_Sessions_OneActivePerUser");
        });

        modelBuilder.Entity<PomodoroSettings>(b => b.HasKey(s => s.UserId));
    }
}
