using System.ComponentModel.DataAnnotations;
using CalendarService.Models;

namespace CalendarService.DTOs;

public record CreateEventDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    [StringLength(4000)] string? Description = null,
    [StringLength(200)] string? Location = null,
    bool IsAllDay = false,
    EventColor Color = EventColor.Default,
    [Range(0, 40_320)] int? ReminderMinutesBefore = null,
    RecurrenceFrequency Recurrence = RecurrenceFrequency.None,
    [Range(1, 365)] int RecurrenceInterval = 1,
    DateTimeOffset? RecurrenceEndDate = null);

// Same shape as create; PUT replaces every editable field
public record UpdateEventDto(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    [StringLength(4000)] string? Description,
    [StringLength(200)] string? Location,
    bool IsAllDay,
    EventColor Color,
    [Range(0, 40_320)] int? ReminderMinutesBefore,
    RecurrenceFrequency Recurrence,
    [Range(1, 365)] int RecurrenceInterval,
    DateTimeOffset? RecurrenceEndDate);

public record EventDto(
    Guid Id,
    string Title,
    string? Description,
    string? Location,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool IsAllDay,
    EventColor Color,
    int? ReminderMinutesBefore,
    RecurrenceFrequency Recurrence,
    int RecurrenceInterval,
    DateTimeOffset? RecurrenceEndDate,
    EventSource Source,
    string SourceKind,
    Guid? SourceId,
    Guid? TaskId,
    string? TaskStatus,
    string? TaskPriority,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ExternalId,
    string? ExternalProvider);

/// <summary>One concrete occurrence in a range; recurring events produce one per repetition.</summary>
public record OccurrenceDto(
    Guid EventId,
    string Title,
    string? Location,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool IsAllDay,
    EventColor Color,
    bool IsRecurring,
    EventSource Source,
    string SourceKind,
    Guid? SourceId,
    Guid? TaskId,
    string? TaskStatus,
    string? TaskPriority,
    string? ExternalId,
    string? ExternalProvider);

public record AgendaDayDto(DateOnly Date, List<OccurrenceDto> Items);

public record ConflictDto(OccurrenceDto First, OccurrenceDto Second, DateTimeOffset OverlapStart, DateTimeOffset OverlapEnd);

public record TimeSlotDto(DateTimeOffset Start, DateTimeOffset End, int Minutes);
