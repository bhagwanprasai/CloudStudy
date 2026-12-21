namespace TaskService.DTOs;

public record TaskAnalyticsDto(
    int Days,
    List<DayCountDto> Daily,
    int CompletedInWindow,
    int CreatedInWindow,
    int OnTimeCompleted,
    int LateCompleted,
    List<PriorityCountDto> ByPriority,
    List<TagCountDto> ByTag);

public record DayCountDto(DateOnly Date, int Created, int Completed);

public record PriorityCountDto(string Priority, int Todo, int Done);

public record TagCountDto(string Tag, int Completed);
