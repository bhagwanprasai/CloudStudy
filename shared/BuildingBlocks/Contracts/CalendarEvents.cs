namespace BuildingBlocks.Contracts;

// Integration events any module publishes (via its outbox) so CalendarService mirrors
// them on the main calendar: scheduled study reviews, workouts, ... TaskService keeps
// its own older TaskEvent contract; new modules use this generic one.
public static class CalendarEventTypes
{
    public const string Scheduled = "Scheduled";
    public const string Updated = "Updated";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

/// <summary>
/// One mirrored calendar entry. (SourceKind, SourceId) identifies the owning entity in
/// the publishing service; delivery is idempotent and order-tolerant (OccurredAt).
/// </summary>
public record CalendarSyncPayload(
    string SourceKind,
    Guid SourceId,
    string UserId,
    string Title,
    string? Status,
    string? Color,
    DateTimeOffset? Start,
    DateTimeOffset? End,
    bool IsAllDay,
    bool Hidden,
    DateTimeOffset OccurredAt);
