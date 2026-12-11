namespace TaskService.Models;

// Transactional outbox: events are saved in the same transaction as the task change,
// then OutboxPublisher forwards them to SNS (Floci locally) where CalendarService picks them up.
public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Type { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
