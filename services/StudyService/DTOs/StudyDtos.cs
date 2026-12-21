using System.ComponentModel.DataAnnotations;

namespace StudyService.DTOs;

public record SubjectDto(Guid Id, string Name, string? Color, string? Description, bool IsArchived,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public record CreateSubjectDto(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [StringLength(20)] string? Color = null,
    [StringLength(2000)] string? Description = null);

public record UpdateSubjectDto(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [StringLength(20)] string? Color,
    [StringLength(2000)] string? Description,
    bool IsArchived);

public record ReviewCardDto(Guid Id, Guid? SubjectId, string Title, string? Details,
    DateTimeOffset NextDueAt, double IntervalDays, double EaseFactor, int Repetitions, int Lapses,
    int ReviewsDone, Guid? TaskId, bool IsDue, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public record CreateReviewCardDto(
    [Required, StringLength(300, MinimumLength = 1)] string Title,
    [StringLength(4000)] string? Details = null,
    Guid? SubjectId = null,
    DateTimeOffset? DueAt = null);

public record GradeReviewDto([Required] string Grade); // Again | Good | Easy

public record StudySessionDto(Guid Id, Guid? SubjectId, string Topic, DateTimeOffset StartedAt,
    int Minutes, Guid? PomodoroSessionId, string? Note, DateTimeOffset CreatedAt);

public record CreateStudySessionDto(
    [Required, StringLength(300, MinimumLength = 1)] string Topic,
    Guid? SubjectId = null,
    DateTimeOffset? StartedAt = null,
    [Range(1, 1440)] int Minutes = 25,
    Guid? PomodoroSessionId = null,
    [StringLength(4000)] string? Note = null);

public record StudyStatsDto(int Subjects, int TotalCards, int DueNow, int DueToday,
    int ReviewsDone, int SessionsLogged, int MinutesLogged, int MinutesLast7Days);

public record StudyAnalyticsDto(int Days, List<StudyDayMinutesDto> Daily);

public record StudyDayMinutesDto(DateOnly Date, int Minutes, int Sessions);
