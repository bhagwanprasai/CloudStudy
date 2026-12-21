using System.Text.Json;
using BuildingBlocks.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using StudyService.Data;
using StudyService.DTOs;
using StudyService.Models;

namespace StudyService.Services;

public class StudyValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public class StudyTrackerService(StudyDbContext db, TaskClient taskClient, TimeProvider time)
{
    private DateTimeOffset Now => time.GetUtcNow();

    // ---------- Subjects ----------

    public async Task<List<SubjectDto>> GetSubjectsAsync(string userId)
        => await db.Subjects.Where(s => s.UserId == userId)
            .OrderBy(s => s.Name)
            .Select(s => ToDto(s))
            .AsNoTracking()
            .ToListAsync();

    public async Task<SubjectDto> CreateSubjectAsync(string userId, CreateSubjectDto dto)
    {
        var subject = new Subject
        {
            UserId = userId,
            Name = dto.Name.Trim(),
            Color = dto.Color,
            Description = dto.Description?.Trim()
        };
        db.Subjects.Add(subject);
        await db.SaveChangesAsync();
        return ToDto(subject);
    }

    public async Task<SubjectDto?> UpdateSubjectAsync(string userId, Guid id, UpdateSubjectDto dto)
    {
        var subject = await db.Subjects.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (subject is null) return null;
        subject.Name = dto.Name.Trim();
        subject.Color = dto.Color;
        subject.Description = dto.Description?.Trim();
        subject.IsArchived = dto.IsArchived;
        Touch(subject);
        await db.SaveChangesAsync();
        return ToDto(subject);
    }

    public async Task<bool> DeleteSubjectAsync(string userId, Guid id)
    {
        var subject = await db.Subjects.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (subject is null) return false;
        // Unfile its cards/sessions instead of leaving dangling subject ids behind.
        foreach (var card in await db.ReviewCards.Where(c => c.SubjectId == id && c.UserId == userId).ToListAsync())
            card.SubjectId = null;
        foreach (var log in await db.SessionLogs.Where(x => x.SubjectId == id && x.UserId == userId).ToListAsync())
            log.SubjectId = null;
        db.Subjects.Remove(subject);
        await db.SaveChangesAsync();
        return true;
    }

    // ---------- Review cards (spaced repetition) ----------

    public async Task<List<ReviewCardDto>> GetCardsAsync(string userId, bool dueOnly = false)
    {
        var query = db.ReviewCards.Where(c => c.UserId == userId);
        if (dueOnly)
            query = query.Where(c => c.NextDueAt <= Now);
        var cards = await query.OrderBy(c => c.NextDueAt).AsNoTracking().ToListAsync();
        return cards.Select(ToDto).ToList();
    }

    public async Task<ReviewCardDto> CreateCardAsync(string userId, CreateReviewCardDto dto)
    {
        var due = dto.DueAt ?? Now.AddDays(1);
        var card = new ReviewCard
        {
            UserId = userId,
            SubjectId = dto.SubjectId,
            Title = dto.Title.Trim(),
            Details = dto.Details?.Trim(),
            NextDueAt = due.ToUniversalTime(),
            IntervalDays = 1,
            EaseFactor = 2.5
        };

        card.TaskId = await taskClient.CreateReviewTaskAsync(userId, card.Title, card.NextDueAt);
        db.ReviewCards.Add(card);
        AddCalendarEvent(CalendarEventTypes.Scheduled, card);
        await db.SaveChangesAsync();
        return ToDto(card);
    }

    public async Task<ReviewCardDto?> GradeCardAsync(string userId, Guid id, string grade)
    {
        var card = await db.ReviewCards.FirstOrDefaultAsync(c => c.UserId == userId && c.Id == id);
        if (card is null) return null;

        var previousDue = card.NextDueAt;
        switch (grade.Trim().ToLowerInvariant())
        {
            case "again":
                card.Lapses++;
                card.Repetitions = 0;
                card.EaseFactor = Math.Max(1.3, card.EaseFactor - 0.2);
                card.IntervalDays = 1;
                break;
            case "good":
                card.IntervalDays = card.Repetitions == 0 ? 1
                    : card.Repetitions == 1 ? 3
                    : Math.Max(1, Math.Round(card.IntervalDays * card.EaseFactor));
                card.Repetitions++;
                break;
            case "easy":
                card.IntervalDays = card.Repetitions == 0 ? 4
                    : Math.Max(1, Math.Round(card.IntervalDays * card.EaseFactor * 1.3));
                card.EaseFactor = Math.Min(2.8, card.EaseFactor + 0.15);
                card.Repetitions++;
                break;
            default:
                throw new StudyValidationException("Grade", "Grade must be Again, Good or Easy.");
        }

        card.ReviewsDone++;
        // Schedule from max(due, now): grading a long-overdue card must not land its
        // next review right back in the past.
        var baseDate = previousDue > Now ? previousDue : Now;
        card.NextDueAt = baseDate.AddDays(card.IntervalDays);
        Touch(card);

        // Close out the finished occurrence's task, then start the next occurrence's.
        if (card.TaskId is { } oldTaskId)
            await taskClient.SetTaskStatusAsync(userId, oldTaskId, "Done");
        card.TaskId = await taskClient.CreateReviewTaskAsync(userId, card.Title, card.NextDueAt);

        AddCalendarEvent(CalendarEventTypes.Updated, card);
        await db.SaveChangesAsync();
        return ToDto(card);
    }

    public async Task<bool> DeleteCardAsync(string userId, Guid id)
    {
        var card = await db.ReviewCards.FirstOrDefaultAsync(c => c.UserId == userId && c.Id == id);
        if (card is null) return false;

        if (card.TaskId is { } taskId)
            await taskClient.SetTaskStatusAsync(userId, taskId, "Cancelled");
        AddCalendarEvent(CalendarEventTypes.Cancelled, card, hidden: true);
        db.ReviewCards.Remove(card);
        await db.SaveChangesAsync();
        return true;
    }

    // ---------- Session log ----------

    public async Task<List<StudySessionDto>> GetSessionsAsync(string userId)
        => await db.SessionLogs.Where(s => s.UserId == userId)
            .OrderByDescending(s => s.StartedAt)
            .Take(100)
            .Select(s => ToDto(s))
            .AsNoTracking()
            .ToListAsync();

    public async Task<StudySessionDto> CreateSessionAsync(string userId, CreateStudySessionDto dto)
    {
        var started = (dto.StartedAt ?? Now).ToUniversalTime();
        var session = new StudySessionLog
        {
            UserId = userId,
            SubjectId = dto.SubjectId,
            Topic = dto.Topic.Trim(),
            StartedAt = started,
            Minutes = dto.Minutes,
            PomodoroSessionId = dto.PomodoroSessionId,
            Note = dto.Note?.Trim()
        };
        db.SessionLogs.Add(session);
        await db.SaveChangesAsync();
        return ToDto(session);
    }

    public async Task<bool> DeleteSessionAsync(string userId, Guid id)
    {
        var session = await db.SessionLogs.FirstOrDefaultAsync(s => s.UserId == userId && s.Id == id);
        if (session is null) return false;
        db.SessionLogs.Remove(session);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<StudyStatsDto> GetStatsAsync(string userId, TimeZoneInfo? tz = null)
    {
        var now = Now;
        tz ??= TimeZoneInfo.Utc;
        var localToday = TimeZoneInfo.ConvertTime(now, tz).Date;
        var endOfToday = new DateTimeOffset(localToday.AddDays(1), TimeZoneInfo.ConvertTime(now, tz).Offset).ToUniversalTime();
        var weekAgo = now.AddDays(-7);
        return new StudyStatsDto(
            Subjects: await db.Subjects.CountAsync(s => s.UserId == userId && !s.IsArchived),
            TotalCards: await db.ReviewCards.CountAsync(c => c.UserId == userId),
            DueNow: await db.ReviewCards.CountAsync(c => c.UserId == userId && c.NextDueAt <= now),
            DueToday: await db.ReviewCards.CountAsync(c => c.UserId == userId && c.NextDueAt < endOfToday),
            ReviewsDone: await db.ReviewCards.Where(c => c.UserId == userId).SumAsync(c => c.ReviewsDone),
            SessionsLogged: await db.SessionLogs.CountAsync(s => s.UserId == userId),
            MinutesLogged: await db.SessionLogs.Where(s => s.UserId == userId).SumAsync(s => s.Minutes),
            MinutesLast7Days: await db.SessionLogs
                .Where(s => s.UserId == userId && s.StartedAt >= weekAgo)
                .SumAsync(s => s.Minutes));
    }

    public async Task<StudyAnalyticsDto> GetAnalyticsAsync(string userId, int days, TimeZoneInfo? tz = null)
    {
        days = Math.Clamp(days, 1, 90);
        var zone = tz ?? TimeZoneInfo.Utc;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, zone).DateTime);
        var start = today.AddDays(-(days - 1));

        // Pull a little beyond the window so time-zone offsets cannot clip edge days; bucketing filters to [start, today].
        var since = Now.AddDays(-days - 2);
        var logs = await db.SessionLogs
            .Where(s => s.UserId == userId && s.StartedAt >= since)
            .Select(s => new { s.StartedAt, s.Minutes })
            .AsNoTracking()
            .ToListAsync();

        var byDay = logs
            .GroupBy(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.StartedAt, zone).DateTime))
            .ToDictionary(g => g.Key, g => (Minutes: g.Sum(s => s.Minutes), Sessions: g.Count()));

        var daily = Enumerable.Range(0, days)
            .Select(i => start.AddDays(i))
            .Select(d =>
            {
                var day = byDay.GetValueOrDefault(d);
                return new StudyDayMinutesDto(d, day.Minutes, day.Sessions);
            })
            .ToList();

        return new StudyAnalyticsDto(days, daily);
    }

    // ---------- Helpers ----------

    private void AddCalendarEvent(string type, ReviewCard card, bool hidden = false)
    {
        var payload = new CalendarSyncPayload(
            SourceKind: "Study",
            SourceId: card.Id,
            UserId: card.UserId,
            Title: $"Review: {card.Title}",
            Status: null,
            Color: "Blue",
            Start: card.NextDueAt.AddMinutes(-25),
            End: card.NextDueAt,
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

    private void Touch(Subject s) => s.UpdatedAt = Now;
    private void Touch(ReviewCard c) => c.UpdatedAt = Now;

    private static SubjectDto ToDto(Subject s)
        => new(s.Id, s.Name, s.Color, s.Description, s.IsArchived, s.CreatedAt, s.UpdatedAt);

    private ReviewCardDto ToDto(ReviewCard c)
        => new(c.Id, c.SubjectId, c.Title, c.Details, c.NextDueAt, c.IntervalDays, c.EaseFactor,
            c.Repetitions, c.Lapses, c.ReviewsDone, c.TaskId, c.NextDueAt <= Now, c.CreatedAt, c.UpdatedAt);

    private static StudySessionDto ToDto(StudySessionLog s)
        => new(s.Id, s.SubjectId, s.Topic, s.StartedAt, s.Minutes, s.PomodoroSessionId, s.Note, s.CreatedAt);
}
