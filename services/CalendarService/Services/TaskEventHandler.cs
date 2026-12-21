using BuildingBlocks.Contracts;
using CalendarService.Data;
using CalendarService.Models;
using Microsoft.EntityFrameworkCore;

namespace CalendarService.Services;

/// <summary>
/// Mirrors TaskService tasks onto the calendar. Idempotent and order-tolerant:
/// each entry remembers the OccurredAt of the last event applied, and anything older is ignored.
/// </summary>
public class TaskEventHandler
{
    private static readonly TimeSpan DefaultTaskDuration = TimeSpan.FromMinutes(30);

    private readonly CalendarDbContext _db;
    private readonly TimeProvider _time;
    private readonly ILogger<TaskEventHandler> _logger;

    public TaskEventHandler(CalendarDbContext db, TimeProvider time, ILogger<TaskEventHandler> logger)
    {
        _db = db;
        _time = time;
        _logger = logger;
    }

    public async Task HandleAsync(string eventType, TaskEventPayload payload, CancellationToken ct)
    {
        // Study-review tasks get their calendar entry from StudyService's own mirror;
        // mirroring the task too would show the same review twice.
        if (payload.Tags?.Contains("study-review") == true)
        {
            var duplicate = await _db.Events.FirstOrDefaultAsync(e => e.TaskId == payload.TaskId, ct);
            if (duplicate is not null && !duplicate.IsHidden)
            {
                duplicate.IsHidden = true;
                duplicate.UpdatedAt = _time.GetUtcNow();
                await _db.SaveChangesAsync(ct);
            }
            return;
        }

        var entry = await _db.Events.FirstOrDefaultAsync(e => e.TaskId == payload.TaskId, ct);

        if (entry is not null && entry.LastTaskEventAt >= payload.OccurredAt)
        {
            _logger.LogDebug("Skipping stale {EventType} for task {TaskId}", eventType, payload.TaskId);
            return;
        }

        if (entry is null)
        {
            entry = new CalendarEvent
            {
                UserId = payload.UserId,
                TaskId = payload.TaskId,
                Source = EventSource.Task,
                CreatedAt = _time.GetUtcNow()
            };
            _db.Events.Add(entry);
        }

        entry.Title = payload.Title.Length > 200 ? payload.Title[..200] : payload.Title;
        entry.TaskStatus = payload.Status;
        entry.TaskPriority = payload.Priority;
        entry.SourceKind = "Task";
        entry.SourceId = payload.TaskId;
        entry.LastTaskEventAt = payload.OccurredAt;
        entry.LastSourceEventAt = payload.OccurredAt;
        entry.UpdatedAt = _time.GetUtcNow();

        var window = ScheduleWindow(payload);
        entry.IsHidden = eventType == TaskEventTypes.Deleted
                         || payload.IsArchived
                         || payload.Status == "Cancelled"
                         || window is null;

        if (window is { } w)
        {
            entry.Start = w.Start;
            entry.End = w.End;
            entry.IsAllDay = payload.IsAllDay;
        }

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Applied {EventType} for task {TaskId} (hidden: {Hidden})",
            eventType, payload.TaskId, entry.IsHidden);
    }

    /// <summary>
    /// Start+due: that span. Only due: a block ending at the due time (estimate, or 30 min).
    /// Only start: a block starting then. No dates: not on the calendar.
    /// </summary>
    private static (DateTimeOffset Start, DateTimeOffset End)? ScheduleWindow(TaskEventPayload p)
    {
        var duration = p.EstimatedMinutes is > 0 ? TimeSpan.FromMinutes(p.EstimatedMinutes.Value) : DefaultTaskDuration;

        (DateTimeOffset Start, DateTimeOffset End)? window = (p.StartDate, p.DueDate) switch
        {
            ({ } s, { } d) => (s.ToUniversalTime(), d.ToUniversalTime()),
            (null, { } d) when p.IsAllDay => (d.ToUniversalTime(), d.ToUniversalTime()),
            (null, { } d) => (d.ToUniversalTime() - duration, d.ToUniversalTime()),
            ({ } s, null) when p.IsAllDay => (s.ToUniversalTime(), s.ToUniversalTime()),
            ({ } s, null) => (s.ToUniversalTime(), s.ToUniversalTime() + duration),
            _ => null
        };

        // All-day entries cover at least a full day so day views always include them
        if (window is { } w && p.IsAllDay && w.End < w.Start.AddDays(1))
            window = (w.Start, w.Start.AddDays(1));
        return window;
    }
}
