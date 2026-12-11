namespace PomodoroService.Models;

public class PomodoroSession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // "sub" claim from the AuthService JWT
    public string UserId { get; set; } = string.Empty;

    public SessionType Type { get; set; }
    public SessionStatus Status { get; set; } = SessionStatus.Running;

    public int PlannedSeconds { get; set; }
    public DateTimeOffset StartedAt { get; set; }

    // Set while paused; on resume the paused span is added to PausedSeconds
    public DateTimeOffset? PausedAt { get; set; }
    public int PausedSeconds { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    // Time actually spent in the session, fixed when it ends
    public int ActualSeconds { get; set; }

    // Optional link to a TaskService task (title kept so stats don't need a cross-service call)
    public Guid? TaskId { get; set; }
    public string? TaskTitle { get; set; }
    public string? Note { get; set; }

    public bool IsActive => Status is SessionStatus.Running or SessionStatus.Paused;

    public int ElapsedSeconds(DateTimeOffset now)
    {
        var until = EndedAt ?? PausedAt ?? now;
        return Math.Max(0, (int)(until - StartedAt).TotalSeconds - PausedSeconds);
    }

    public int RemainingSeconds(DateTimeOffset now) => Math.Max(0, PlannedSeconds - ElapsedSeconds(now));
}

public class PomodoroSettings
{
    public string UserId { get; set; } = string.Empty;

    public int FocusMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;

    // A long break replaces the short one after this many focus sessions
    public int LongBreakEvery { get; set; } = 4;

    public bool AutoStartBreaks { get; set; }
    public bool AutoStartFocus { get; set; }

    // Focus sessions per day
    public int DailyGoal { get; set; } = 8;
}

public enum SessionType
{
    Focus,
    ShortBreak,
    LongBreak
}

public enum SessionStatus
{
    Running,
    Paused,
    Completed,
    Cancelled
}
