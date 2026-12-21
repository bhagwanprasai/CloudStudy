using BuildingBlocks.Contracts;
using CalendarService.Data;
using CalendarService.Models;
using Microsoft.EntityFrameworkCore;

namespace CalendarService.Services;

/// <summary>
/// Mirrors generic module events (study reviews, workouts, ...) onto the calendar.
/// Same guarantees as TaskEventHandler: idempotent and order-tolerant via OccurredAt.
/// </summary>
public class CalendarEventHandler
{
    private readonly CalendarDbContext _db;
    private readonly TimeProvider _time;
    private readonly ILogger<CalendarEventHandler> _logger;

    public CalendarEventHandler(CalendarDbContext db, TimeProvider time, ILogger<CalendarEventHandler> logger)
    {
        _db = db;
        _time = time;
        _logger = logger;
    }

    public async Task HandleAsync(string eventType, CalendarSyncPayload payload, CancellationToken ct)
    {
        var kind = string.IsNullOrWhiteSpace(payload.SourceKind) ? "Manual" : payload.SourceKind.Trim();
        var entry = await _db.Events.FirstOrDefaultAsync(
            e => e.SourceKind == kind && e.SourceId == payload.SourceId, ct);

        if (entry is not null && entry.LastSourceEventAt is { } last && last >= payload.OccurredAt)
        {
            _logger.LogDebug("Skipping stale {EventType} for {Kind} {SourceId}",
                eventType, kind, payload.SourceId);
            return;
        }

        var source = Enum.TryParse<EventSource>(kind, ignoreCase: true, out var parsed)
            ? parsed
            : EventSource.Manual;

        if (entry is null)
        {
            entry = new CalendarEvent
            {
                UserId = payload.UserId,
                SourceKind = kind,
                SourceId = payload.SourceId,
                Source = source,
                // Legacy task columns stay populated for Task-kind mirrors.
                TaskId = source == EventSource.Task ? payload.SourceId : null,
                CreatedAt = _time.GetUtcNow()
            };
            _db.Events.Add(entry);
        }

        entry.Title = payload.Title.Length > 200 ? payload.Title[..200] : payload.Title;
        entry.TaskStatus = payload.Status;
        entry.Source = source;
        entry.LastSourceEventAt = payload.OccurredAt;
        entry.UpdatedAt = _time.GetUtcNow();

        var hidden = payload.Hidden
                     || eventType == CalendarEventTypes.Cancelled
                     || payload.Status == "Cancelled"
                     || payload.Start is null;
        entry.IsHidden = hidden;

        if (payload.Start is { } start)
        {
            var end = payload.End is { } e && e > start ? e : start.AddMinutes(30);
            entry.Start = start.ToUniversalTime();
            entry.End = end.ToUniversalTime();
            entry.IsAllDay = payload.IsAllDay;
            if (payload.IsAllDay && entry.End < entry.Start.AddDays(1))
                entry.End = entry.Start.AddDays(1);
        }

        if (Enum.TryParse<EventColor>(payload.Color ?? string.Empty, ignoreCase: true, out var color))
            entry.Color = color;

        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Applied {EventType} for {Kind} {SourceId} (hidden: {Hidden})",
            eventType, kind, payload.SourceId, hidden);
    }
}
