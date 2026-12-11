using System.ComponentModel.DataAnnotations;
using PomodoroService.Models;

namespace PomodoroService.DTOs;

public record StartSessionDto(
    // Defaults to the suggested next session type
    SessionType? Type = null,
    // Defaults to the user's configured length for that type
    [Range(1, 240)] int? Minutes = null,
    Guid? TaskId = null,
    [StringLength(200)] string? TaskTitle = null);

public record EndSessionDto([StringLength(1000)] string? Note = null);

public record SettingsDto(
    [Range(1, 240)] int FocusMinutes,
    [Range(1, 60)] int ShortBreakMinutes,
    [Range(1, 120)] int LongBreakMinutes,
    [Range(1, 12)] int LongBreakEvery,
    bool AutoStartBreaks,
    bool AutoStartFocus,
    [Range(1, 50)] int DailyGoal);

public record SessionDto(
    Guid Id,
    SessionType Type,
    SessionStatus Status,
    int PlannedSeconds,
    int ElapsedSeconds,
    int RemainingSeconds,
    DateTimeOffset StartedAt,
    // When the timer will hit zero if left running (null unless running)
    DateTimeOffset? EndsAt,
    DateTimeOffset? EndedAt,
    Guid? TaskId,
    string? TaskTitle,
    string? Note);

public record NextSessionDto(SessionType Type, int Minutes, int FocusSessionsUntilLongBreak);

public record SessionQueryDto
{
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public SessionType? Type { get; init; }
    public SessionStatus? Status { get; init; }
    public Guid? TaskId { get; init; }
    [Range(1, int.MaxValue)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 20;
}

public record PagedResult<T>(List<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public record DailyFocusDto(DateOnly Date, int FocusSessions, int FocusMinutes);

public record TaskFocusDto(Guid TaskId, string? TaskTitle, int FocusSessions, int FocusMinutes);

public record PomodoroStatsDto(
    int TodayFocusSessions,
    int TodayFocusMinutes,
    int DailyGoal,
    double TodayGoalProgress,
    int WeekFocusMinutes,
    int CurrentStreakDays,
    int TotalFocusSessions,
    int TotalFocusMinutes,
    List<DailyFocusDto> Last7Days,
    List<TaskFocusDto> TopTasks);
