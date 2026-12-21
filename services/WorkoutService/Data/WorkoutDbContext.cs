using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using WorkoutService.Models;

namespace WorkoutService.Data;

public class WorkoutDbContext(DbContextOptions<WorkoutDbContext> options) : DbContext(options),
    IOutboxDbContext
{
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<WorkoutTemplate> WorkoutTemplates => Set<WorkoutTemplate>();
    public DbSet<TemplateItem> TemplateItems => Set<TemplateItem>();
    public DbSet<WorkoutSession> Sessions => Set<WorkoutSession>();
    public DbSet<SessionExercise> SessionExercises => Set<SessionExercise>();
    public DbSet<SetLog> SetLogs => Set<SetLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    DbSet<OutboxMessage> IOutboxDbContext.OutboxMessages => OutboxMessages;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Exercise>(b =>
        {
            b.Property(e => e.UserId).IsRequired();
            b.Property(e => e.Name).HasMaxLength(150).IsRequired();
            b.Property(e => e.MuscleGroup).HasMaxLength(80);
            b.Property(e => e.Notes).HasMaxLength(2000);
            b.HasIndex(e => new { e.UserId, e.Name });
        });

        modelBuilder.Entity<WorkoutTemplate>(b =>
        {
            b.Property(t => t.UserId).IsRequired();
            b.Property(t => t.Name).HasMaxLength(150).IsRequired();
            b.Property(t => t.Description).HasMaxLength(2000);
            b.HasMany(t => t.Items).WithOne(i => i.Template!)
                .HasForeignKey(i => i.TemplateId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TemplateItem>(b =>
        {
            b.Property(i => i.ExerciseName).HasMaxLength(150).IsRequired();
        });

        modelBuilder.Entity<WorkoutSession>(b =>
        {
            b.Property(s => s.UserId).IsRequired();
            b.Property(s => s.Title).HasMaxLength(200).IsRequired();
            b.Property(s => s.Notes).HasMaxLength(2000);
            b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
            b.HasMany(s => s.Exercises).WithOne(e => e.Session!)
                .HasForeignKey(e => e.SessionId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(s => new { s.UserId, s.ScheduledAt });
        });

        modelBuilder.Entity<SessionExercise>(b =>
        {
            b.Property(e => e.ExerciseName).HasMaxLength(150).IsRequired();
            b.HasMany(e => e.Sets).WithOne(s => s.SessionExercise!)
                .HasForeignKey(s => s.SessionExerciseId).OnDelete(DeleteBehavior.Cascade);
        });

        OutboxModel.Configure(modelBuilder);
    }
}
