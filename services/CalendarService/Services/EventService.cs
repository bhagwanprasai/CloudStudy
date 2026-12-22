using CalendarService.Data;
using CalendarService.DTOs;
using CalendarService.Models;
using Microsoft.EntityFrameworkCore;

namespace CalendarService.Services;

public class CalendarValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

/// <summary>Thrown when trying to edit an entry that another service owns (task/study/workout mirror).</summary>
public class TaskOwnedEventException()
    : Exception("This entry mirrors an item owned by another module. Change it there (e.g. reschedule the task/workout/study review in its own service).");

public class EventService
{
    public static readonly TimeSpan MaxRange = TimeSpan.FromDays(366);
    private const int MaxOccurrencesPerEvent = 1000;

    private readonly CalendarDbContext _db;
    private readonly TimeProvider _time;
    private readonly ExternalSyncService _externalSync;

    public EventService(CalendarDbContext db, TimeProvider time, ExternalSyncService externalSync)
    {
        _db = db;
        _time = time;
        _externalSync = externalSync;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    // ---------- Queries ----------

    public async Task<EventDto?> GetAsync(string userId, Guid id)
        => await Visible(userId).Where(e => e.Id == id).AsNoTracking().FirstOrDefaultAsync() is { } ev
            ? ToDto(ev)
            : null;

    /// <summary>All occurrences overlapping [from, to), recurring events expanded, sorted by start.</summary>
    public async Task<List<OccurrenceDto>> GetOccurrencesAsync(
        string userId, DateTimeOffset from, DateTimeOffset to, bool includeTasks = true)
    {
        ValidateRange(from, to);
        var fromUtc = from.ToUniversalTime();
        var toUtc = to.ToUniversalTime();

        var query = Visible(userId).Where(e =>
            (e.Recurrence == RecurrenceFrequency.None && e.Start < toUtc && e.End > fromUtc)
            || (e.Recurrence != RecurrenceFrequency.None && e.Start < toUtc
                                                         && (e.RecurrenceEndDate == null || e.RecurrenceEndDate >= fromUtc)));
        if (!includeTasks)
            query = query.Where(e => e.Source == EventSource.Manual);

        var events = await query.AsNoTracking().ToListAsync();

        return events
            .SelectMany(e => Expand(e, fromUtc, toUtc))
            .OrderBy(o => o.Start)
            .ThenBy(o => o.Title)
            .ToList();
    }

    /// <summary>Occurrences for the next N days grouped by local date (all-day items first in each day).</summary>
    public async Task<List<AgendaDayDto>> GetAgendaAsync(string userId, int days, TimeZoneInfo tz)
    {
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, tz).DateTime);
        var from = LocalMidnightUtc(localToday, tz);
        var to = LocalMidnightUtc(localToday.AddDays(days), tz);

        var occurrences = await GetOccurrencesAsync(userId, from, to);

        // Multi-day events appear on every day they cover
        var result = new List<AgendaDayDto>();
        for (var day = localToday; day < localToday.AddDays(days); day = day.AddDays(1))
        {
            var dayStart = LocalMidnightUtc(day, tz);
            var dayEnd = LocalMidnightUtc(day.AddDays(1), tz);
            var items = occurrences
                .Where(o => o.Start < dayEnd && o.End > dayStart)
                .OrderByDescending(o => o.IsAllDay)
                .ThenBy(o => o.Start)
                .ToList();
            if (items.Count > 0) result.Add(new AgendaDayDto(day, items));
        }

        return result;
    }

    /// <summary>Pairs of timed (non all-day) occurrences that overlap.</summary>
    public async Task<List<ConflictDto>> GetConflictsAsync(string userId, DateTimeOffset from, DateTimeOffset to)
    {
        var timed = (await GetOccurrencesAsync(userId, from, to))
            .Where(o => !o.IsAllDay && o.End > o.Start)
            .ToList();

        var conflicts = new List<ConflictDto>();
        for (var i = 0; i < timed.Count; i++)
        {
            // Sorted by start, so stop once the next item starts after this one ends
            for (var j = i + 1; j < timed.Count && timed[j].Start < timed[i].End; j++)
            {
                var overlapEnd = timed[i].End < timed[j].End ? timed[i].End : timed[j].End;
                conflicts.Add(new ConflictDto(timed[i], timed[j], timed[j].Start, overlapEnd));
            }
        }

        return conflicts;
    }

    /// <summary>Gaps of at least <paramref name="minutes"/> between timed occurrences inside the working window of a local day.</summary>
    public async Task<List<TimeSlotDto>> GetFreeSlotsAsync(
        string userId, DateOnly date, TimeOnly dayStart, TimeOnly dayEnd, int minutes, TimeZoneInfo tz)
    {
        if (dayEnd <= dayStart)
            throw new CalendarValidationException("dayEnd", "dayEnd must be after dayStart.");

        var windowStart = ToUtc(date.ToDateTime(dayStart), tz);
        var windowEnd = ToUtc(date.ToDateTime(dayEnd), tz);

        // Don't offer slots that are already in the past
        if (windowStart < Now) windowStart = Now;
        if (windowStart >= windowEnd) return [];

        var busy = (await GetOccurrencesAsync(userId, windowStart, windowEnd))
            .Where(o => !o.IsAllDay)
            .Select(o => (Start: o.Start < windowStart ? windowStart : o.Start, End: o.End > windowEnd ? windowEnd : o.End))
            .OrderBy(b => b.Start);

        var slots = new List<TimeSlotDto>();
        var cursor = windowStart;
        foreach (var (start, end) in busy)
        {
            AddSlot(cursor, start);
            if (end > cursor) cursor = end;
        }

        AddSlot(cursor, windowEnd);
        return slots;

        void AddSlot(DateTimeOffset s, DateTimeOffset e)
        {
            if ((e - s).TotalMinutes >= minutes)
                slots.Add(new TimeSlotDto(s, e, (int)(e - s).TotalMinutes));
        }
    }

    // ---------- Commands (manual events only) ----------

    public async Task<EventDto> CreateAsync(string userId, CreateEventDto dto)
    {
        var ev = new CalendarEvent
        {
            UserId = userId,
            CreatedAt = Now
        };
        Apply(ev, dto.Title, dto.Description, dto.Location, dto.Start, dto.End, dto.IsAllDay, dto.Color,
            dto.ReminderMinutesBefore, dto.Recurrence, dto.RecurrenceInterval, dto.RecurrenceEndDate);

        _db.Events.Add(ev);
        await _db.SaveChangesAsync();
        await _externalSync.PushUpsertAsync(ev);
        return ToDto(ev);
    }

    public async Task<EventDto?> UpdateAsync(string userId, Guid id, UpdateEventDto dto)
    {
        var ev = await Visible(userId).FirstOrDefaultAsync(e => e.Id == id);
        if (ev is null) return null;
        if (ev.Source != EventSource.Manual) throw new TaskOwnedEventException();

        Apply(ev, dto.Title, dto.Description, dto.Location, dto.Start, dto.End, dto.IsAllDay, dto.Color,
            dto.ReminderMinutesBefore, dto.Recurrence, dto.RecurrenceInterval, dto.RecurrenceEndDate);
        await _db.SaveChangesAsync();
        await _externalSync.PushUpsertAsync(ev);
        return ToDto(ev);
    }

    public async Task<bool> DeleteAsync(string userId, Guid id)
    {
        var ev = await Visible(userId).FirstOrDefaultAsync(e => e.Id == id);
        if (ev is null) return false;
        if (ev.Source != EventSource.Manual) throw new TaskOwnedEventException();

        await _externalSync.PushDeleteAsync(ev);
        _db.Events.Remove(ev);
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>Next N days (from now) as one iCalendar document, recurring events expanded.</summary>
    public async Task<string> ExportIcsAsync(string userId, int days)
    {
        var from = Now;
        var to = from.AddDays(days);
        var occurrences = await GetOccurrencesAsync(userId, from, to);

        var sb = new System.Text.StringBuilder();
        void Line(string value) => sb.Append(value).Append("\r\n");

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Productivity Suite//Calendar//EN");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line("X-WR-CALNAME:Productivity Suite");

        foreach (var o in occurrences)
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{o.EventId}-{o.Start.UtcDateTime:yyyyMMdd'T'HHmmss}@productivity-suite");
            Line($"DTSTAMP:{Now.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
            if (o.IsAllDay)
            {
                // All-day DTEND is exclusive: the day after the start date.
                Line($"DTSTART;VALUE=DATE:{o.Start.UtcDateTime:yyyyMMdd}");
                Line($"DTEND;VALUE=DATE:{o.Start.UtcDateTime.Date.AddDays(1):yyyyMMdd}");
            }
            else
            {
                Line($"DTSTART:{o.Start.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
                Line($"DTEND:{o.End.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
            }
            Line($"SUMMARY:{EscapeIcs(o.Title)}");
            if (!string.IsNullOrWhiteSpace(o.Location))
                Line($"LOCATION:{EscapeIcs(o.Location)}");
            Line($"CATEGORIES:{o.Source}");
            Line("END:VEVENT");
        }

        Line("END:VCALENDAR");
        return sb.ToString();
    }

    private static string EscapeIcs(string value) => value
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n");

    // ---------- Helpers ----------

    private IQueryable<CalendarEvent> Visible(string userId)
        => _db.Events.Where(e => e.UserId == userId && !e.IsHidden);

    private void Apply(CalendarEvent ev, string title, string? description, string? location,
        DateTimeOffset start, DateTimeOffset end, bool isAllDay, EventColor color, int? reminder,
        RecurrenceFrequency recurrence, int interval, DateTimeOffset? recurrenceEnd)
    {
        if (end < start)
            throw new CalendarValidationException("End", "End cannot be before start.");
        if (recurrence != RecurrenceFrequency.None && recurrenceEnd is { } re && re < start)
            throw new CalendarValidationException("RecurrenceEndDate", "Recurrence end date cannot be before the start.");

        ev.Title = title.Trim();
        ev.Description = description?.Trim();
        ev.Location = location?.Trim();
        ev.Start = start.ToUniversalTime();
        ev.End = end.ToUniversalTime();
        ev.IsAllDay = isAllDay;
        ev.Color = color;
        ev.ReminderMinutesBefore = reminder;
        ev.Recurrence = recurrence;
        ev.RecurrenceInterval = interval;
        ev.RecurrenceEndDate = recurrence == RecurrenceFrequency.None ? null : recurrenceEnd?.ToUniversalTime();
        ev.UpdatedAt = Now;
    }

    private static void ValidateRange(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from)
            throw new CalendarValidationException("to", "'to' must be after 'from'.");
        if (to - from > MaxRange)
            throw new CalendarValidationException("to", $"The range can be at most {MaxRange.TotalDays} days.");
    }

    internal static IEnumerable<OccurrenceDto> Expand(CalendarEvent e, DateTimeOffset from, DateTimeOffset to)
    {
        var duration = e.End - e.Start;

        if (e.Recurrence == RecurrenceFrequency.None)
        {
            yield return ToOccurrence(e, e.Start, e.End);
            yield break;
        }

        // Daily/weekly have a fixed period, so jump close to the range instead of walking from the first occurrence
        var first = 0;
        var period = e.Recurrence switch
        {
            RecurrenceFrequency.Daily => TimeSpan.FromDays(e.RecurrenceInterval),
            RecurrenceFrequency.Weekly => TimeSpan.FromDays(7 * e.RecurrenceInterval),
            _ => (TimeSpan?)null
        };
        if (period is { } p && from - duration > e.Start)
            first = (int)((from - duration - e.Start).Ticks / p.Ticks);

        for (var i = first; i < first + MaxOccurrencesPerEvent; i++)
        {
            // Always offset from the original start so monthly events on the 31st don't drift to the 28th
            var start = Advance(e.Start, e.Recurrence, e.RecurrenceInterval * i);
            if (start >= to) yield break;
            if (e.RecurrenceEndDate is { } until && start > until) yield break;

            var end = start + duration;
            if (end > from || (duration == TimeSpan.Zero && start >= from))
                yield return ToOccurrence(e, start, end);
        }
    }

    private static DateTimeOffset Advance(DateTimeOffset date, RecurrenceFrequency freq, int steps) => freq switch
    {
        RecurrenceFrequency.Daily => date.AddDays(steps),
        RecurrenceFrequency.Weekly => date.AddDays(7 * steps),
        RecurrenceFrequency.Monthly => date.AddMonths(steps),
        RecurrenceFrequency.Yearly => date.AddYears(steps),
        _ => date
    };

    private static DateTimeOffset LocalMidnightUtc(DateOnly date, TimeZoneInfo tz) => ToUtc(date.ToDateTime(TimeOnly.MinValue), tz);

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo tz)
        => new(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz), TimeSpan.Zero);

    private static OccurrenceDto ToOccurrence(CalendarEvent e, DateTimeOffset start, DateTimeOffset end) => new(
        e.Id, e.Title, e.Location, start, end, e.IsAllDay, e.Color,
        e.Recurrence != RecurrenceFrequency.None, e.Source, e.SourceKind ?? e.Source.ToString(), e.SourceId ?? e.TaskId,
        e.TaskId, e.TaskStatus, e.TaskPriority, e.ExternalId, e.ExternalProvider);

    private static EventDto ToDto(CalendarEvent e) => new(
        e.Id, e.Title, e.Description, e.Location, e.Start, e.End, e.IsAllDay, e.Color, e.ReminderMinutesBefore,
        e.Recurrence, e.RecurrenceInterval, e.RecurrenceEndDate, e.Source, e.SourceKind ?? e.Source.ToString(),
        e.SourceId ?? e.TaskId, e.TaskId, e.TaskStatus, e.TaskPriority,
        e.CreatedAt, e.UpdatedAt, e.ExternalId, e.ExternalProvider);
}
