using System.ComponentModel.DataAnnotations;
using WorkoutService.Models;

namespace WorkoutService.DTOs;

public record ExerciseDto(Guid Id, string Name, string? MuscleGroup, string? Notes,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public record CreateExerciseDto(
    [Required, StringLength(150, MinimumLength = 1)] string Name,
    [StringLength(80)] string? MuscleGroup = null,
    [StringLength(2000)] string? Notes = null);

public record TemplateItemDto(string ExerciseName, int TargetSets, int TargetReps, int Order);

public record WorkoutTemplateDto(Guid Id, string Name, string? Description,
    List<TemplateItemDto> Items, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public record CreateTemplateDto(
    [Required, StringLength(150, MinimumLength = 1)] string Name,
    [StringLength(2000)] string? Description = null,
    List<TemplateItemDto>? Items = null);

public record SetLogDto(int SetNumber, int Reps, double? WeightKg);

public record SessionExerciseDto(string ExerciseName, int Order, List<SetLogDto> Sets);

public record WorkoutSessionDto(Guid Id, Guid? TemplateId, string Title, DateTimeOffset ScheduledAt,
    int DurationMinutes, WorkoutSessionStatus Status, string? Notes,
    List<SessionExerciseDto> Exercises, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public record ScheduleFromTemplateDto(
    [Required] Guid TemplateId,
    DateTimeOffset ScheduledAt,
    [Range(5, 1440)] int DurationMinutes = 60);

public record CreateSessionDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    DateTimeOffset ScheduledAt,
    [Range(5, 1440)] int DurationMinutes = 60,
    [StringLength(2000)] string? Notes = null,
    List<SessionExerciseDto>? Exercises = null);

public record CompleteSessionDto(List<SessionExerciseDto>? Exercises = null,
    [StringLength(2000)] string? Notes = null);

public record WorkoutStatsDto(int TotalSessions, int CompletedSessions, int PlannedSessions,
    int CompletedThisWeek, int MinutesCompleted, int CurrentStreakWeeks, int ExerciseLibrary);

public record WorkoutAnalyticsDto(int Days, List<WorkoutDayMinutesDto> Daily);

public record WorkoutDayMinutesDto(DateOnly Date, int CompletedSessions, int Minutes);
