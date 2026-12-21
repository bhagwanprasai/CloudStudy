using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using StudyService.Models;

namespace StudyService.Data;

public class StudyDbContext(DbContextOptions<StudyDbContext> options) : DbContext(options),
    IOutboxDbContext
{
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<ReviewCard> ReviewCards => Set<ReviewCard>();
    public DbSet<StudySessionLog> SessionLogs => Set<StudySessionLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    DbSet<OutboxMessage> IOutboxDbContext.OutboxMessages => OutboxMessages;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Subject>(b =>
        {
            b.Property(s => s.UserId).IsRequired();
            b.Property(s => s.Name).HasMaxLength(120).IsRequired();
            b.Property(s => s.Color).HasMaxLength(20);
            b.Property(s => s.Description).HasMaxLength(2000);
            b.HasIndex(s => new { s.UserId, s.IsArchived });
        });

        modelBuilder.Entity<ReviewCard>(b =>
        {
            b.Property(c => c.UserId).IsRequired();
            b.Property(c => c.Title).HasMaxLength(300).IsRequired();
            b.Property(c => c.Details).HasMaxLength(4000);
            b.HasIndex(c => new { c.UserId, c.NextDueAt });
            b.HasIndex(c => c.SubjectId);
        });

        modelBuilder.Entity<StudySessionLog>(b =>
        {
            b.Property(s => s.UserId).IsRequired();
            b.Property(s => s.Topic).HasMaxLength(300).IsRequired();
            b.Property(s => s.Note).HasMaxLength(4000);
            b.HasIndex(s => new { s.UserId, s.StartedAt });
        });

        OutboxModel.Configure(modelBuilder);
    }
}
