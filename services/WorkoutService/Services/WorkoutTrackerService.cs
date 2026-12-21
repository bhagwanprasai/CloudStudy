using System.Text.Json;
using BuildingBlocks.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using WorkoutService.Data;
using WorkoutService.DTOs;
using WorkoutService.Models;

namespace WorkoutService.Services;

public class WorkoutValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public class WorkoutTrackerService(WorkoutDbContext db, TimeProvider time)
{
    private DateTimeOffset Now => time.GetUtcNow();

    // ---------- Exercise library ----------

    public async Task<List<ExerciseDto>> GetExercisesAsync(string userId)
    {
        var exercises = await db.Exercises.Where(e => e.UserId == userId)
            .OrderBy(e => e.Name).AsNoTracking().ToListAsync();
        return exercises.Select(ToDto).ToList();
    }

    public async Task<ExerciseDto> CreateExerciseAsync(string userId, CreateExerciseDto dto)
    {
        var exercise = new Exercise
        {
            UserId = userId,
            Name = dto.Name.Trim(),
            MuscleGroup = dto.MuscleGroup?.Trim(),
            Notes = dto.Notes?.Trim()
        };
        db.Exercises.Add(exercise);
        await db.SaveChangesAsync();
        return ToDto(exercise);
    }

    public async Task<bool> DeleteExerciseAsync(string userId, Guid id)
    {
        var exercise = await db.Exercises.FirstOrDefaultAsync(e => e.UserId == userId && e.Id == id);
        if (exercise is null) return false;
        db.Exercises.Remove(exercise);
        await db.SaveChangesAsync();
        return true;
    }

    // ---------- Templates ----------

    public async Task<List<WorkoutTemplateDto>> GetTemplatesAsync(string userId)
    {
        var templates = await db.WorkoutTemplates
            .Where(t => t.UserId == userId)
            .Include(t => t.Items)
            .OrderBy(t => t.Name)
            .AsNoTracking()
            .ToListAsync();
        return templates.Select(ToDto).ToList();
    }

    public async Task<WorkoutTemplateDto> CreateTemplateAsync(string userId, CreateTemplateDto dto)
    {
        var template = new WorkoutTemplate
        {
            UserId = userId,
            Name = dto.Name.Trim(),
            Description = dto.Description?.Trim(),
            Items = BuildItems(dto.Items)
        };
        db.WorkoutTemplates.Add(template);
        await db.SaveChangesAsync();
        return ToDto(template);
    }

    public async Task<WorkoutTemplateDto?> UpdateTemplateAsync(string userId, Guid id, CreateTemplateDto dto)
    {
        var template = await db.WorkoutTemplates
            .Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId);
        if (template is null) return null;

        template.Name = dto.Name.Trim();
        template.Description = dto.Description?.Trim();
        // Replace via the DbSet (not the tracked navigation collection — clearing/adding
        // there makes EF try to UPDATE the severed orphans and fails concurrency checks).
        db.Set<TemplateItem>().RemoveRange(template.Items.ToList());
        var newItems = BuildItems(dto.Items);
        foreach (var item in newItems) item.TemplateId = template.Id;
        db.Set<TemplateItem>().AddRange(newItems);
        template.UpdatedAt = Now;
        await db.SaveChangesAsync();
        var reloaded = await db.WorkoutTemplates.Include(t => t.Items)
            .AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        return ToDto(reloaded!);
    }

    public async Task<bool> DeleteTemplateAsync(string userId, Guid id)
    {
        var template = await db.WorkoutTemplates.FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId);
        if (template is null) return false;
        db.WorkoutTemplates.Remove(template);
        await db.SaveChangesAsync();
        return true;
    }

    // ---------- Sessions ----------

    public async Task<List<WorkoutSessionDto>> GetSessionsAsync(string userId, WorkoutSessionStatus? status = null)
    {
        var query = db.Sessions.Where(s => s.UserId == userId);
        if (status is { } st) query = query.Where(s => s.Status == st);
        var sessions = await LoadSessions(query.OrderByDescending(s => s.ScheduledAt));
        return sessions.Select(ToDto).ToList();
    }

    public async Task<WorkoutSessionDto?> ScheduleFromTemplateAsync(
        string userId, ScheduleFromTemplateDto dto)
    {
        var template = await db.WorkoutTemplates
            .Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == dto.TemplateId && t.UserId == userId);
        if (template is null) return null;

        var session = new WorkoutSession
        {
            UserId = userId,
            TemplateId = template.Id,
            Title = template.Name,
            ScheduledAt = dto.ScheduledAt.ToUniversalTime(),
            DurationMinutes = dto.DurationMinutes,
            Exercises = template.Items
                .OrderBy(i => i.Order)
                .Select((item, idx) => new SessionExercise
                {
                    ExerciseName = item.ExerciseName,
                    Order = idx,
                    Sets = Enumerable.Range(1, Math.Max(1, item.TargetSets))
                        .Select(n => new SetLog { SetNumber = n, Reps = item.TargetReps })
                        .ToList()
                })
                .ToList()
        };
        return await SaveSessionAsync(session);
    }

    public async Task<WorkoutSessionDto> CreateSessionAsync(string userId, CreateSessionDto dto)
    {
        var session = new WorkoutSession
        {
            UserId = userId,
            Title = dto.Title.Trim(),
            ScheduledAt = dto.ScheduledAt.ToUniversalTime(),
            DurationMinutes = dto.DurationMinutes,
            Notes = dto.Notes?.Trim(),
            Exercises = BuildSessionExercises(dto.Exercises)
        };
        return await SaveSessionAsync(session);
    }

    public async Task<WorkoutSessionDto?> CompleteSessionAsync(string userId, Guid id, CompleteSessionDto dto)
    {
        var session = await LoadSessionTrackedAsync(userId, id);
        if (session is null) return null;

        if (dto.Exercises is { Count: > 0 })
        {
            // Same replacement pattern as templates: delete/insert via the DbSet with
            // explicit FKs, then reload — mutating the tracked collection breaks EF.
            db.Set<SessionExercise>().RemoveRange(session.Exercises.ToList());
            var built = BuildSessionExercises(dto.Exercises);
            foreach (var exercise in built) exercise.SessionId = session.Id;
            db.Set<SessionExercise>().AddRange(built);
        }
        if (!string.IsNullOrWhiteSpace(dto.Notes)) session.Notes = dto.Notes.Trim();
        session.Status = WorkoutSessionStatus.Completed;
        session.UpdatedAt = Now;
        AddCalendarEvent(CalendarEventTypes.Completed, session);
        await db.SaveChangesAsync();
        var reloaded = await LoadSessionAsync(userId, id);
        return ToDto(reloaded!);
    }

    public async Task<WorkoutSessionDto?> SkipSessionAsync(string userId, Guid id)
    {
        var session = await LoadSessionTrackedAsync(userId, id);
        if (session is null) return null;
        session.Status = WorkoutSessionStatus.Skipped;
        session.UpdatedAt = Now;
        AddCalendarEvent(CalendarEventTypes.Cancelled, session, hidden: true);
        await db.SaveChangesAsync();
        return ToDto(session);
    }

    public async Task<bool> DeleteSessionAsync(string userId, Guid id)
    {
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (session is null) return false;
        AddCalendarEvent(CalendarEventTypes.Cancelled, session, hidden: true);
        db.Sessions.Remove(session);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<WorkoutStatsDto> GetStatsAsync(string userId)
    {
        var sessions = await db.Sessions
            .Where(s => s.UserId == userId)
            .Select(s => new { s.Status, s.ScheduledAt, s.DurationMinutes })
            .AsNoTracking()
            .ToListAsync();

        var now = Now;
        var weekAgo = now.AddDays(-7);
        var completed = sessions.Where(s => s.Status == WorkoutSessionStatus.Completed).ToList();

        // Streak in whole weeks with >= 1 completed workout (current week gets grace).
        var streak = 0;
        var cursor = StartOfWeek(now);
        if (!completed.Any(s => s.ScheduledAt >= cursor)) cursor = cursor.AddDays(-7);
        while (completed.Any(s => s.ScheduledAt >= cursor && s.ScheduledAt < cursor.AddDays(7)))
        {
            streak++;
            cursor = cursor.AddDays(-7);
        }

        return new WorkoutStatsDto(
            TotalSessions: sessions.Count,
            CompletedSessions: completed.Count,
            PlannedSessions: sessions.Count(s => s.Status == WorkoutSessionStatus.Planned),
            CompletedThisWeek: completed.Count(s => s.ScheduledAt >= weekAgo),
            MinutesCompleted: completed.Sum(s => s.DurationMinutes),
            CurrentStreakWeeks: streak,
            ExerciseLibrary: await db.Exercises.CountAsync(e => e.UserId == userId));
    }

    public async Task<WorkoutAnalyticsDto> GetAnalyticsAsync(string userId, int days, TimeZoneInfo? tz = null)
    {
        days = Math.Clamp(days, 1, 90);
        var zone = tz ?? TimeZoneInfo.Utc;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, zone).DateTime);
        var start = today.AddDays(-(days - 1));

        // Pull a little beyond the window so time-zone offsets cannot clip edge days; bucketing filters to [start, today].
        var since = Now.AddDays(-days - 2);
        var sessions = await db.Sessions
            .Where(s => s.UserId == userId && s.Status == WorkoutSessionStatus.Completed && s.UpdatedAt >= since)
            .Select(s => new { s.UpdatedAt, s.DurationMinutes })
            .AsNoTracking()
            .ToListAsync();

        var byDay = sessions
            .GroupBy(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.UpdatedAt, zone).DateTime))
            .ToDictionary(g => g.Key, g => (CompletedSessions: g.Count(), Minutes: g.Sum(s => s.DurationMinutes)));

        var daily = Enumerable.Range(0, days)
            .Select(i => start.AddDays(i))
            .Select(d =>
            {
                var day = byDay.GetValueOrDefault(d);
                return new WorkoutDayMinutesDto(d, day.CompletedSessions, day.Minutes);
            })
            .ToList();

        return new WorkoutAnalyticsDto(days, daily);
    }

    // ---------- Helpers ----------

    private async Task<WorkoutSessionDto> SaveSessionAsync(WorkoutSession session)
    {
        db.Sessions.Add(session);
        AddCalendarEvent(CalendarEventTypes.Scheduled, session);
        await db.SaveChangesAsync();
        var loaded = await LoadSessionAsync(session.UserId, session.Id);
        return ToDto(loaded!);
    }

    private async Task<WorkoutSession?> LoadSessionAsync(string userId, Guid id)
    {
        var sessions = await LoadSessions(db.Sessions.Where(s => s.Id == id && s.UserId == userId));
        return sessions.FirstOrDefault();
    }

    private async Task<WorkoutSession?> LoadSessionTrackedAsync(string userId, Guid id)
        => await db.Sessions
            .Where(s => s.Id == id && s.UserId == userId)
            .Include(s => s.Exercises).ThenInclude(e => e.Sets)
            .FirstOrDefaultAsync();

    private async Task<List<WorkoutSession>> LoadSessions(IQueryable<WorkoutSession> query)
        => await query
            .Include(s => s.Exercises).ThenInclude(e => e.Sets)
            .AsNoTracking()
            .ToListAsync();

    private void AddCalendarEvent(string type, WorkoutSession session, bool hidden = false)
    {
        var payload = new CalendarSyncPayload(
            SourceKind: "Workout",
            SourceId: session.Id,
            UserId: session.UserId,
            Title: session.Title,
            Status: session.Status.ToString(),
            Color: "Orange",
            Start: session.ScheduledAt,
            End: session.ScheduledAt.AddMinutes(session.DurationMinutes),
            IsAllDay: false,
            Hidden: hidden,
            OccurredAt: Now);
        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = type,
            Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            OccurredAt = Now
        });
    }

    private static List<TemplateItem> BuildItems(List<TemplateItemDto>? items, WorkoutTemplate? existing = null)
        => (items ?? [])
            .Where(i => !string.IsNullOrWhiteSpace(i.ExerciseName))
            .Select((i, idx) => new TemplateItem
            {
                ExerciseName = i.ExerciseName.Trim(),
                TargetSets = Math.Clamp(i.TargetSets, 1, 20),
                TargetReps = Math.Clamp(i.TargetReps, 1, 200),
                Order = idx
            })
            .ToList();

    private static List<SessionExercise> BuildSessionExercises(List<SessionExerciseDto>? exercises)
        => (exercises ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e.ExerciseName))
            .OrderBy(e => e.Order)
            .Select((e, idx) => new SessionExercise
            {
                ExerciseName = e.ExerciseName.Trim(),
                Order = idx,
                Sets = (e.Sets ?? [])
                    .OrderBy(s => s.SetNumber)
                    .Select((s, n) => new SetLog
                    {
                        SetNumber = n + 1,
                        Reps = Math.Clamp(s.Reps, 0, 1000),
                        WeightKg = s.WeightKg is < 0 ? null : s.WeightKg
                    })
                    .ToList()
            })
            .ToList();

    private static DateTimeOffset StartOfWeek(DateTimeOffset value)
    {
        var date = value.Date;
        var diff = ((int)value.DayOfWeek + 6) % 7; // Monday start
        return new DateTimeOffset(date.AddDays(-diff), value.Offset).ToUniversalTime();
    }

    private static ExerciseDto ToDto(Exercise e)
        => new(e.Id, e.Name, e.MuscleGroup, e.Notes, e.CreatedAt, e.UpdatedAt);

    private static WorkoutTemplateDto ToDto(WorkoutTemplate t)
        => new(t.Id, t.Name, t.Description,
            t.Items.OrderBy(i => i.Order)
                .Select(i => new TemplateItemDto(i.ExerciseName, i.TargetSets, i.TargetReps, i.Order)).ToList(),
            t.CreatedAt, t.UpdatedAt);

    private static WorkoutSessionDto ToDto(WorkoutSession s)
        => new(s.Id, s.TemplateId, s.Title, s.ScheduledAt, s.DurationMinutes, s.Status, s.Notes,
            s.Exercises.OrderBy(e => e.Order)
                .Select(e => new SessionExerciseDto(e.ExerciseName, e.Order,
                    e.Sets.OrderBy(x => x.SetNumber)
                        .Select(x => new SetLogDto(x.SetNumber, x.Reps, x.WeightKg)).ToList()))
                .ToList(),
            s.CreatedAt, s.UpdatedAt);
}
