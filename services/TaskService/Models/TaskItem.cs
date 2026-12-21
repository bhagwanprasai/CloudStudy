namespace TaskService.Models;

// Named TaskItem to avoid clashing with System.Threading.Tasks.Task
public class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // "sub" claim from the AuthService JWT; no FK since users live in another service's DB
    public string UserId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    public TaskItemStatus Status { get; set; } = TaskItemStatus.Todo;
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;

    public DateTimeOffset? StartDate { get; set; }
    public DateTimeOffset? DueDate { get; set; }
    public bool IsAllDay { get; set; }
    public int? EstimatedMinutes { get; set; }
    public DateTimeOffset? ReminderAt { get; set; }

    public RecurrenceFrequency Recurrence { get; set; } = RecurrenceFrequency.None;
    public int RecurrenceInterval { get; set; } = 1;

    public DateTimeOffset? RecurrenceEndDate { get; set; }

    // Links every occurrence of a recurring task back to the first one
    public Guid? RecurrenceSeriesId { get; set; }

    // Set when this instance was materialized from a RoutineTemplate (one per scheduled
    // date; the pair is unique so the materializer can never create a duplicate).
    public Guid? RoutineTemplateId { get; set; }
    public DateOnly? RoutineDate { get; set; }

    public List<string> Tags { get; set; } = [];
    public List<SubTask> SubTasks { get; set; } = [];

    public bool IsArchived { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class SubTask
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TaskItemId { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public int Order { get; set; }
}

public enum TaskItemStatus
{
    Todo,
    InProgress,
    Done,
    Cancelled
}

public enum TaskPriority
{
    Low,
    Medium,
    High,
    Urgent
}

public enum RecurrenceFrequency
{
    None,
    Daily,
    Weekly,
    Monthly,
    Yearly
}