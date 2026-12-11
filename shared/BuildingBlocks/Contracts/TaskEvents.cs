namespace BuildingBlocks.Contracts;

// Integration events published by TaskService (via its outbox) and consumed by CalendarService.
// Only carry what the calendar needs to place / move / remove an entry.
public static class TaskEventTypes
{
    public const string Created = "TaskCreated";
    public const string Updated = "TaskUpdated";
    public const string Rescheduled = "TaskRescheduled";
    public const string Completed = "TaskCompleted";
    public const string Deleted = "TaskDeleted";
}

public record TaskEventPayload(
    Guid TaskId,
    string UserId,
    string Title,
    string Status,
    string Priority,
    DateTimeOffset? StartDate,
    DateTimeOffset? DueDate,
    bool IsAllDay,
    int? EstimatedMinutes,
    bool IsArchived,
    DateTimeOffset OccurredAt);
