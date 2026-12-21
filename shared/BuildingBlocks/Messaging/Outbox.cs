using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Messaging;

/// <summary>
/// Generic outbox row for services that publish calendar events (TaskService predates
/// this and keeps its own copy in its Models). Each such service exposes its DbSet
/// through <see cref="IOutboxDbContext"/> and registers <see cref="OutboxPublisher{TContext}"/>.
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Type { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

public interface IOutboxDbContext
{
    DbSet<OutboxMessage> OutboxMessages { get; }
}

/// <summary>Envelope posted to a receiver's internal endpoint; payload stays opaque JSON.</summary>
public sealed record OutboxEnvelope(Guid EventId, string EventType, JsonElement Payload);

/// <summary>Shared config for the outbox entity in a service's DbContext.</summary>
public static class OutboxModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.Property(m => m.Type).HasMaxLength(100).IsRequired();
            b.Property(m => m.Payload).HasColumnType("jsonb").IsRequired();
            b.HasIndex(m => m.ProcessedAt);
        });
    }
}
