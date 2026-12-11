using Microsoft.EntityFrameworkCore;
using NotesService.Models;

namespace NotesService.Data;

public class NotesDbContext : DbContext
{
    public NotesDbContext(DbContextOptions<NotesDbContext> options) : base(options)
    {
    }

    public DbSet<Note> Notes => Set<Note>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Note>(b =>
        {
            b.Property(n => n.UserId).IsRequired();
            b.Property(n => n.Title).HasMaxLength(200);
            b.Property(n => n.Content).HasMaxLength(20_000);
            b.Property(n => n.Color).HasConversion<string>().HasMaxLength(20);

            b.HasGeneratedTsVectorColumn(n => n.SearchVector, "english", n => new { n.Title, n.Content })
                .HasIndex(n => n.SearchVector)
                .HasMethod("GIN");

            b.HasIndex(n => new { n.UserId, n.DeletedAt, n.IsArchived });
            b.HasIndex(n => n.Tags).HasMethod("gin");
            b.HasIndex(n => n.TaskId);
        });
    }
}
