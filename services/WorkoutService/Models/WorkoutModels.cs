namespace WorkoutService.Models;

public class Exercise
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? MuscleGroup { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A reusable workout blueprint (e.g. "Push Day"); scheduling it stamps out a session.</summary>
public class WorkoutTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public List<TemplateItem> Items { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class TemplateItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TemplateId { get; set; }
    public WorkoutTemplate? Template { get; set; }
    public string ExerciseName { get; set; } = string.Empty;
    public int TargetSets { get; set; }
    public int TargetReps { get; set; }
    public int Order { get; set; }
}

/// <summary>A scheduled (or completed/skipped) workout. Mirrors to the calendar via the outbox.</summary>
public class WorkoutSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public Guid? TemplateId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset ScheduledAt { get; set; }
    public int DurationMinutes { get; set; } = 60;
    public WorkoutSessionStatus Status { get; set; } = WorkoutSessionStatus.Planned;
    public string? Notes { get; set; }
    public List<SessionExercise> Exercises { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class SessionExercise
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public WorkoutSession? Session { get; set; }
    public string ExerciseName { get; set; } = string.Empty;
    public int Order { get; set; }
    public List<SetLog> Sets { get; set; } = [];
}

public class SetLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionExerciseId { get; set; }
    public SessionExercise? SessionExercise { get; set; }
    public int SetNumber { get; set; }
    public int Reps { get; set; }
    public double? WeightKg { get; set; }
}

public enum WorkoutSessionStatus
{
    Planned,
    Completed,
    Skipped
}
