using System.ComponentModel.DataAnnotations;
using TaskService.Models;

namespace TaskService.DTOs;

public record CreateTaskDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    [StringLength(4000)] string? Description,
    TaskPriority Priority = TaskPriority.Medium,
    DateTimeOffset? StartDate = null,
    DateTimeOffset? DueDate = null,
    bool IsAllDay = false,
    [Range(1, 10_000)] int? EstimatedMinutes = null,
    DateTimeOffset? ReminderAt = null,
    RecurrenceFrequency Recurrence = RecurrenceFrequency.None,
    [Range(1, 365)] int RecurrenceInterval = 1,
    DateTimeOffset? RecurrenceEndDate = null,
    List<string>? Tags = null,
    List<string>? SubTasks = null,
    // Routine creation through the normal task API: when IsRoutine, this creates a
    // RoutineTemplate (Weekdays bitmask Mon=bit0, TimeZoneId IANA) instead of a task;
    // DueDate/StartDate give the first scheduled date and time of day.
    bool IsRoutine = false,
    int? Weekdays = null,
    string? TimeZoneId = null);

// Full replace of the editable fields (PUT semantics)
public record UpdateTaskDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    [StringLength(4000)] string? Description,
    TaskItemStatus Status,
    TaskPriority Priority,
    DateTimeOffset? StartDate,
    DateTimeOffset? DueDate,
    bool IsAllDay,
    [Range(1, 10_000)] int? EstimatedMinutes,
    DateTimeOffset? ReminderAt,
    RecurrenceFrequency Recurrence,
    [Range(1, 365)] int RecurrenceInterval,
    DateTimeOffset? RecurrenceEndDate,
    List<string>? Tags);

public record UpdateStatusDto(TaskItemStatus Status);

public record RescheduleTaskDto(DateTimeOffset? StartDate, DateTimeOffset? DueDate);

public record CreateSubTaskDto([Required, StringLength(200, MinimumLength = 1)] string Title);

public record UpdateSubTaskDto([StringLength(200, MinimumLength = 1)] string? Title, bool? IsCompleted, int? Order);

public class TaskQueryDto
{
    public TaskItemStatus? Status { get; set; }
    public TaskPriority? Priority { get; set; }
    public string? Tag { get; set; }
    public string? Search { get; set; }
    public DateTimeOffset? DueFrom { get; set; }
    public DateTimeOffset? DueTo { get; set; }
    public bool? Overdue { get; set; }
    public bool IncludeArchived { get; set; }
    public bool IncludeCompleted { get; set; } = true;
    public bool RoutineOnly { get; set; }

    // dueDate | priority | createdAt | updatedAt | title
    public string SortBy { get; set; } = "dueDate";
    public bool Descending { get; set; }

    [Range(1, int.MaxValue)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;
}

public record SubTaskDto(Guid Id, string Title, bool IsCompleted, int Order);

public record TaskDto(
    Guid Id,
    string Title,
    string? Description,
    TaskItemStatus Status,
    TaskPriority Priority,
    DateTimeOffset? StartDate,
    DateTimeOffset? DueDate,
    bool IsAllDay,
    int? EstimatedMinutes,
    DateTimeOffset? ReminderAt,
    RecurrenceFrequency Recurrence,
    int RecurrenceInterval,
    DateTimeOffset? RecurrenceEndDate,
    Guid? RecurrenceSeriesId,
    Guid? RoutineTemplateId,
    DateOnly? RoutineDate,
    List<string> Tags,
    List<SubTaskDto> SubTasks,
    bool IsOverdue,
    bool IsArchived,
    DateTimeOffset? CompletedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public record PagedResult<T>(List<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public record TaskStatsDto(
    int Total,
    int Todo,
    int InProgress,
    int Done,
    int Cancelled,
    int Overdue,
    int DueToday,
    int CompletedThisWeek);

// Returned when completing a recurring task spawns the next occurrence
public record CompleteTaskResultDto(TaskDto Completed, TaskDto? NextOccurrence);
