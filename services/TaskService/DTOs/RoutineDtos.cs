using System.ComponentModel.DataAnnotations;
using TaskService.Models;

namespace TaskService.DTOs;

// Weekdays is a bitmask: bit 0 = Monday .. bit 6 = Sunday. TimeOfDayMinutes null = all-day.
public record CreateRoutineDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    [StringLength(4000)] string? Description,
    [Range(1, 127)] int Weekdays,
    [Range(0, 1439)] int? TimeOfDayMinutes = null,
    [Range(1, 10_000)] int EstimatedMinutes = 60,
    TaskPriority Priority = TaskPriority.Medium,
    [Range(0, 40_320)] int? ReminderMinutesBefore = null,
    List<string>? Tags = null,
    List<string>? Checklist = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    [StringLength(60)] string? TimeZoneId = null);

public record UpdateRoutineDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    [StringLength(4000)] string? Description,
    [Range(1, 127)] int Weekdays,
    [Range(0, 1439)] int? TimeOfDayMinutes,
    [Range(1, 10_000)] int EstimatedMinutes,
    TaskPriority Priority,
    [Range(0, 40_320)] int? ReminderMinutesBefore,
    List<string>? Tags,
    List<string>? Checklist,
    DateOnly? StartDate,
    DateOnly? EndDate,
    [StringLength(60)] string? TimeZoneId,
    bool IsActive);

public record RoutineDto(
    Guid Id,
    string Title,
    string? Description,
    int Weekdays,
    int? TimeOfDayMinutes,
    int EstimatedMinutes,
    TaskPriority Priority,
    int? ReminderMinutesBefore,
    List<string> Tags,
    List<string> Checklist,
    bool IsActive,
    DateOnly StartDate,
    DateOnly? EndDate,
    string TimeZoneId,
    int CurrentStreakDays,
    int CompletedLast7,
    int ScheduledLast7,
    int CompletionPercent30,
    Guid? TodaysTaskId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
