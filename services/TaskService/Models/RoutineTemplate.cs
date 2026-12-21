namespace TaskService.Models;

/// <summary>
/// A Notion-style daily routine template. The materializer turns it into one concrete
/// task per scheduled weekday (see TaskItemService.Routines); the template itself never
/// appears on the calendar — its instances do, through the normal task mirror.
/// </summary>
public class RoutineTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    // Bitmask: bit 0 = Monday .. bit 6 = Sunday.
    public int Weekdays { get; set; }

    // Minutes after local midnight, or null for an all-day routine task.
    public int? TimeOfDayMinutes { get; set; }
    public int EstimatedMinutes { get; set; } = 60;
    public int? ReminderMinutesBefore { get; set; }

    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public List<string> Tags { get; set; } = [];
    public List<string> Checklist { get; set; } = [];

    public bool IsActive { get; set; } = true;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }

    // IANA id, e.g. "Asia/Kathmandu"; "today" is evaluated in this zone.
    public string TimeZoneId { get; set; } = "UTC";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
