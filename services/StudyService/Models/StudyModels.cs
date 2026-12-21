namespace StudyService.Models;

public class Subject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
    public string? Description { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A concept to keep fresh through spaced repetition. SM-2-lite scheduling:
/// grade Again/Good/Easy moves NextDueAt; each due occurrence also exists as a
/// TaskService task (TaskId) and a CalendarService mirror (via the outbox).
/// </summary>
public class ReviewCard
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public Guid? SubjectId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Details { get; set; }

    public DateTimeOffset NextDueAt { get; set; }
    public double IntervalDays { get; set; } = 1;
    public double EaseFactor { get; set; } = 2.5;
    public int Repetitions { get; set; }
    public int Lapses { get; set; }
    public int ReviewsDone { get; set; }

    /// <summary>The TaskService task for the current occurrence, if creation succeeded.</summary>
    public Guid? TaskId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A logged study session, optionally linked to a Pomodoro session id.</summary>
public class StudySessionLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public Guid? SubjectId { get; set; }
    public string Topic { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public int Minutes { get; set; }
    public Guid? PomodoroSessionId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
