namespace CalendarService.Models;

public class CalendarEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // "sub" claim from the AuthService JWT
    public string UserId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Location { get; set; }

    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public bool IsAllDay { get; set; }
    public EventColor Color { get; set; } = EventColor.Default;
    public int? ReminderMinutesBefore { get; set; }

    public RecurrenceFrequency Recurrence { get; set; } = RecurrenceFrequency.None;
    public int RecurrenceInterval { get; set; } = 1;
    public DateTimeOffset? RecurrenceEndDate { get; set; }

    public EventSource Source { get; set; } = EventSource.Manual;

    // ---- Module sync (Source != Manual); owned by the publishing service's events,
    //      read-only through this API. (SourceKind, SourceId) is the generic identity;
    //      TaskId/TaskStatus/TaskPriority are kept for the original TaskService mirror. ----
    public string? SourceKind { get; set; }
    public Guid? SourceId { get; set; }
    public Guid? TaskId { get; set; }
    public string? TaskStatus { get; set; }
    public string? TaskPriority { get; set; }

    // OccurredAt of the last applied source event; older (out-of-order) events are ignored
    public DateTimeOffset? LastTaskEventAt { get; set; }
    public DateTimeOffset? LastSourceEventAt { get; set; }

    // ---- External calendar sync (Source == External mirrors; Manual rows may carry
    //      ExternalId after being pushed to a connected provider) ----
    public string? ExternalId { get; set; }
    public string? ExternalProvider { get; set; }
    public string? ExternalCalendarId { get; set; }

    // Task entry hidden from the calendar (task deleted, archived, cancelled or unscheduled).
    // The row is kept so a late, out-of-order event can't bring it back.
    public bool IsHidden { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum EventSource
{
    Manual,
    Task,
    Study,
    Workout,
    External
}

public enum EventColor
{
    Default,
    Red,
    Orange,
    Yellow,
    Green,
    Blue,
    Purple,
    Gray
}

public enum RecurrenceFrequency
{
    None,
    Daily,
    Weekly,
    Monthly,
    Yearly
}
