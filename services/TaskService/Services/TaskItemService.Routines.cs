using BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;
using TaskService.DTOs;
using TaskService.Models;

namespace TaskService.Services;

/// <summary>
/// Routine templates: CRUD plus the materializer that turns an active template into
/// one task per scheduled weekday. Instances are plain tasks (Recurrence = None, so
/// completing one never spawns another — the materializer owns generation) and flow
/// through the existing task → calendar outbox unchanged.
/// </summary>
public partial class TaskItemService
{
    // ---------- CRUD ----------

    public async Task<List<RoutineDto>> GetRoutinesAsync(string userId)
    {
        await EnsureRoutinesTodayAsync(userId);
        var templates = await _db.RoutineTemplates
            .Where(r => r.UserId == userId)
            .OrderBy(r => r.Title)
            .AsNoTracking()
            .ToListAsync();
        var result = new List<RoutineDto>(templates.Count);
        foreach (var template in templates)
            result.Add(await ToRoutineDtoAsync(template));
        return result;
    }

    public async Task<RoutineDto> CreateRoutineAsync(string userId, CreateRoutineDto dto)
    {
        var template = new RoutineTemplate
        {
            UserId = userId,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            Weekdays = dto.Weekdays,
            TimeOfDayMinutes = dto.TimeOfDayMinutes,
            EstimatedMinutes = dto.EstimatedMinutes,
            Priority = dto.Priority,
            ReminderMinutesBefore = dto.ReminderMinutesBefore,
            Tags = NormalizeTags(dto.Tags),
            Checklist = NormalizeChecklist(dto.Checklist),
            IsActive = true,
            StartDate = dto.StartDate ?? LocalToday(dto.TimeZoneId),
            EndDate = dto.EndDate,
            TimeZoneId = NormalizeTimeZone(dto.TimeZoneId)
        };
        ValidateTemplate(template);

        _db.RoutineTemplates.Add(template);
        await _db.SaveChangesAsync();
        await EnsureRoutinesTodayAsync(userId);
        return await ToRoutineDtoAsync(template);
    }

    public async Task<RoutineDto?> UpdateRoutineAsync(string userId, Guid id, UpdateRoutineDto dto)
    {
        var template = await _db.RoutineTemplates.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId);
        if (template is null) return null;

        template.Title = dto.Title.Trim();
        template.Description = dto.Description?.Trim();
        template.Weekdays = dto.Weekdays;
        template.TimeOfDayMinutes = dto.TimeOfDayMinutes;
        template.EstimatedMinutes = dto.EstimatedMinutes;
        template.Priority = dto.Priority;
        template.ReminderMinutesBefore = dto.ReminderMinutesBefore;
        template.Tags = NormalizeTags(dto.Tags);
        template.Checklist = NormalizeChecklist(dto.Checklist);
        template.IsActive = dto.IsActive;
        template.StartDate = dto.StartDate ?? template.StartDate;
        template.EndDate = dto.EndDate;
        template.TimeZoneId = NormalizeTimeZone(dto.TimeZoneId, template.TimeZoneId);
        Touch(template);
        ValidateTemplate(template);

        await _db.SaveChangesAsync();
        await EnsureRoutinesTodayAsync(userId);
        return await ToRoutineDtoAsync(template);
    }

    public async Task<bool> DeleteRoutineAsync(string userId, Guid id)
    {
        var template = await _db.RoutineTemplates.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId);
        if (template is null) return false;

        // Instances stay as ordinary tasks; only future materialization stops.
        _db.RoutineTemplates.Remove(template);
        await _db.SaveChangesAsync();
        return true;
    }

    // ---------- Materializer ----------

    /// <summary>Creates today's instance for each of the user's active templates that is due today.</summary>
    public async Task EnsureRoutinesTodayAsync(string userId)
    {
        var templates = await _db.RoutineTemplates
            .Where(r => r.UserId == userId && r.IsActive)
            .ToListAsync();
        var changed = false;
        foreach (var template in templates)
        {
            var tz = ResolveTemplateZone(template.TimeZoneId);
            var today = LocalToday(tz);
            changed |= await MaterializeAsync(template, today, tz);
        }
        if (changed) await _db.SaveChangesAsync();
    }

    /// <summary>Background pass: same guarantee for every user, without waiting for them to open the app.</summary>
    public async Task EnsureRoutinesForAllUsersAsync()
    {
        var userIds = await _db.RoutineTemplates
            .Where(r => r.IsActive)
            .Select(r => r.UserId)
            .Distinct()
            .ToListAsync();
        foreach (var userId in userIds)
            await EnsureRoutinesTodayAsync(userId);
    }

    private async Task<bool> MaterializeAsync(RoutineTemplate template, DateOnly date, TimeZoneInfo tz)
    {
        if (!IsScheduled(template, date)) return false;

        var exists = await _db.Tasks.AnyAsync(t =>
            t.RoutineTemplateId == template.Id && t.RoutineDate == date);
        if (exists) return false;

        var task = BuildRoutineTask(template, date, tz);
        _db.Tasks.Add(task);
        AddEvent(TaskEventTypes.Created, task);
        return true;
    }

    private static TaskItem BuildRoutineTask(RoutineTemplate template, DateOnly date, TimeZoneInfo tz)
    {
        DateTimeOffset? start = null, due;
        var isAllDay = template.TimeOfDayMinutes is null;
        if (template.TimeOfDayMinutes is { } minutes)
        {
            var local = date.ToDateTime(new TimeOnly(minutes / 60, minutes % 60));
            start = ToUtc(local, tz);
            due = start.Value.AddMinutes(template.EstimatedMinutes);
        }
        else
        {
            due = ToUtc(date.ToDateTime(TimeOnly.MinValue), tz);
        }

        var task = new TaskItem
        {
            UserId = template.UserId,
            Title = template.Title,
            Description = template.Description,
            Priority = template.Priority,
            StartDate = start,
            DueDate = due,
            IsAllDay = isAllDay,
            EstimatedMinutes = template.EstimatedMinutes,
            ReminderAt = template.ReminderMinutesBefore is { } reminder
                ? (start ?? due)?.AddMinutes(-reminder)
                : null,
            Recurrence = RecurrenceFrequency.None,
            RoutineTemplateId = template.Id,
            RoutineDate = date,
            Tags = [.. template.Tags],
            SubTasks = template.Checklist
                .Select((s, i) => new SubTask { Title = s, Order = i })
                .ToList()
        };

        return task;
    }

    /// <summary>
    /// Creates a routine from the unified task-create payload (IsRoutine=true):
    /// builds the template from the task's schedule fields, materializes today when
    /// scheduled, and returns today's instance (or a preview of the first one).
    /// </summary>
    private async Task<TaskDto> CreateRoutineFromTaskAsync(string userId, CreateTaskDto dto)
    {
        var timeZoneId = NormalizeTimeZone(dto.TimeZoneId);
        var tz = ResolveTemplateZone(timeZoneId);

        DateOnly startDate;
        int? timeOfDayMinutes = null;
        var anchor = dto.DueDate ?? dto.StartDate;
        if (anchor is { } anchorValue)
        {
            var local = TimeZoneInfo.ConvertTime(anchorValue.ToUniversalTime(), tz);
            startDate = DateOnly.FromDateTime(local.DateTime);
            if (!dto.IsAllDay)
                timeOfDayMinutes = local.Hour * 60 + local.Minute;
        }
        else
        {
            startDate = LocalToday(tz);
        }

        int? reminderMinutes = null;
        if (dto.ReminderAt is { } reminderAt && anchor is { } anchorEnd)
        {
            var diff = (anchorEnd.ToUniversalTime() - reminderAt.ToUniversalTime()).TotalMinutes;
            if (diff is >= 0 and <= 40_320) reminderMinutes = (int)diff;
        }

        var template = new RoutineTemplate
        {
            UserId = userId,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            Weekdays = dto.Weekdays ?? 0,
            TimeOfDayMinutes = timeOfDayMinutes,
            EstimatedMinutes = dto.EstimatedMinutes ?? 60,
            Priority = dto.Priority,
            ReminderMinutesBefore = reminderMinutes,
            Tags = NormalizeTags(dto.Tags),
            Checklist = NormalizeChecklist(dto.SubTasks),
            IsActive = true,
            StartDate = startDate,
            EndDate = dto.RecurrenceEndDate is { } end
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(end.ToUniversalTime(), tz).DateTime)
                : null,
            TimeZoneId = timeZoneId
        };
        ValidateTemplate(template);

        _db.RoutineTemplates.Add(template);
        await _db.SaveChangesAsync();
        await EnsureRoutinesTodayAsync(userId);

        var today = LocalToday(tz);
        var instance = await _db.Tasks
            .Include(t => t.SubTasks)
            .FirstOrDefaultAsync(t => t.RoutineTemplateId == template.Id && t.RoutineDate == today);
        if (instance is not null)
            return ToDto(instance);

        // Not scheduled today: return a preview of the first upcoming instance so the
        // caller still gets a TaskDto-shaped response (nothing is persisted for it).
        var first = startDate;
        while (!IsScheduled(template, first) && first < startDate.AddDays(366))
            first = first.AddDays(1);
        return ToDto(BuildRoutineTask(template, first, tz));
    }

    // ---------- Stats ----------

    private async Task<RoutineDto> ToRoutineDtoAsync(RoutineTemplate r)
    {
        var tz = ResolveTemplateZone(r.TimeZoneId);
        var today = LocalToday(tz);

        var instances = await _db.Tasks
            .Where(t => t.RoutineTemplateId == r.Id && t.RoutineDate != null)
            .Select(t => new { Date = t.RoutineDate!.Value, t.Status })
            .AsNoTracking()
            .ToListAsync();
        var byDate = instances.ToDictionary(x => x.Date, x => x.Status);

        bool IsDone(DateOnly d) => byDate.TryGetValue(d, out var s) && s == TaskItemStatus.Done;
        bool Scheduled(DateOnly d) => IsScheduled(r, d);

        // Streak: consecutive scheduled days completed, walking back from today.
        // Today itself doesn't break the streak until the day is over.
        var streak = 0;
        var cursor = today;
        var graceUsed = false;
        while (cursor >= r.StartDate && today.DayNumber - cursor.DayNumber <= 366)
        {
            if (Scheduled(cursor))
            {
                if (IsDone(cursor)) streak++;
                else if (cursor == today && !graceUsed) graceUsed = true;
                else break;
            }
            cursor = cursor.AddDays(-1);
        }

        var (done7, scheduled7) = WindowStats(r, today.AddDays(-6), today, IsDone, Scheduled);
        var (done30, scheduled30) = WindowStats(r, today.AddDays(-29), today, IsDone, Scheduled);

        return new RoutineDto(
            r.Id, r.Title, r.Description, r.Weekdays, r.TimeOfDayMinutes, r.EstimatedMinutes,
            r.Priority, r.ReminderMinutesBefore, r.Tags, r.Checklist, r.IsActive,
            r.StartDate, r.EndDate, r.TimeZoneId,
            CurrentStreakDays: streak,
            CompletedLast7: done7,
            ScheduledLast7: scheduled7,
            CompletionPercent30: scheduled30 == 0 ? 0 : (int)Math.Round(done30 * 100.0 / scheduled30),
            TodaysTaskId: instances.FirstOrDefault(x => x.Date == today) is { } todayTask
                ? await _db.Tasks.Where(t => t.RoutineTemplateId == r.Id && t.RoutineDate == today)
                    .Select(t => (Guid?)t.Id).FirstOrDefaultAsync()
                : null,
            r.CreatedAt, r.UpdatedAt);
    }

    private static (int Done, int Scheduled) WindowStats(
        RoutineTemplate r, DateOnly from, DateOnly to, Func<DateOnly, bool> isDone, Func<DateOnly, bool> isScheduled)
    {
        var done = 0;
        var scheduled = 0;
        for (var d = from > r.StartDate ? from : r.StartDate; d <= to; d = d.AddDays(1))
        {
            if (!isScheduled(d)) continue;
            scheduled++;
            if (isDone(d)) done++;
        }
        return (done, scheduled);
    }

    // ---------- Helpers ----------

    private static bool IsScheduled(RoutineTemplate r, DateOnly date)
        => r.IsActive
           && date >= r.StartDate
           && (r.EndDate == null || date <= r.EndDate.Value)
           && (r.Weekdays & (1 << WeekdayIndex(date))) != 0;

    // Bit 0 = Monday .. bit 6 = Sunday
    private static int WeekdayIndex(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    private DateOnly LocalToday(string? timeZoneId) => LocalToday(ResolveTemplateZone(timeZoneId));

    private DateOnly LocalToday(TimeZoneInfo tz)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, tz).DateTime);

    private static TimeZoneInfo ResolveTemplateZone(string? timeZoneId)
        => !string.IsNullOrWhiteSpace(timeZoneId)
           && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone)
            ? zone
            : TimeZoneInfo.Utc;

    private string NormalizeTimeZone(string? timeZoneId, string fallback = "UTC")
    {
        var candidate = string.IsNullOrWhiteSpace(timeZoneId) ? fallback : timeZoneId.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(candidate, out _))
            throw new TaskValidationException("TimeZoneId", $"Unknown time zone '{candidate}'. Use an IANA id like 'Asia/Kathmandu'.");
        return candidate;
    }

    private static DateTimeOffset ToUtc(DateTime localUnspecified, TimeZoneInfo tz)
        => new(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localUnspecified, DateTimeKind.Unspecified), tz),
            TimeSpan.Zero);

    private static List<string> NormalizeChecklist(List<string>? checklist)
        => (checklist ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => Truncate(s.Trim(), 200))
            .Take(50)
            .ToList();

    private static void ValidateTemplate(RoutineTemplate r)
    {
        if (r.Weekdays is < 1 or > 127)
            throw new TaskValidationException(nameof(RoutineTemplate.Weekdays), "Pick at least one weekday.");
        if (r.TimeOfDayMinutes is < 0 or > 1439)
            throw new TaskValidationException(nameof(RoutineTemplate.TimeOfDayMinutes), "Time of day must be within the day.");
        if (r.EndDate is { } end && r.StartDate > end)
            throw new TaskValidationException(nameof(RoutineTemplate.EndDate), "End date cannot be before the start date.");
    }

    private void Touch(RoutineTemplate r) => r.UpdatedAt = Now;
}
