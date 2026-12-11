using Microsoft.EntityFrameworkCore;
using TaskService.Models;

namespace TaskService.Data;

public class TaskDbContext : DbContext
{
    public TaskDbContext(DbContextOptions<TaskDbContext> options) : base(options)
    {
    }

    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<SubTask> SubTasks => Set<SubTask>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaskItem>(b =>
        {
            b.Property(t => t.UserId).IsRequired();
            b.Property(t => t.Title).HasMaxLength(200).IsRequired();
            b.Property(t => t.Description).HasMaxLength(4000);
            b.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            // Priority stays an int so ORDER BY gives Low < Medium < High < Urgent
            b.Property(t => t.Recurrence).HasConversion<string>().HasMaxLength(20);

            // Stored as a Postgres text[] column
            b.Property(t => t.Tags);

            b.HasMany(t => t.SubTasks)
                .WithOne()
                .HasForeignKey(s => s.TaskItemId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(t => new { t.UserId, t.Status });
            b.HasIndex(t => new { t.UserId, t.DueDate });
            b.HasIndex(t => t.Tags).HasMethod("gin");
        });

        modelBuilder.Entity<SubTask>(b =>
        {
            b.Property(s => s.Title).HasMaxLength(200).IsRequired();
        });

        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.Property(m => m.Type).HasMaxLength(100).IsRequired();
            b.Property(m => m.Payload).HasColumnType("jsonb").IsRequired();
            b.HasIndex(m => m.ProcessedAt);
        });
    }
}
