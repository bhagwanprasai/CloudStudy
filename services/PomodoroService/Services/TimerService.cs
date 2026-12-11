using Microsoft.EntityFrameworkCore;
using Npgsql;
using PomodoroService.Data;
using PomodoroService.DTOs;
using PomodoroService.Models;

namespace PomodoroService.Services;

/// <summary>Thrown for invalid state transitions (e.g. pausing a paused timer); mapped to 409.</summary>
public class TimerConflictException(string message) : Exception(message);

public class TimerService
{
    // Focus sessions further back than this don't count towards the next long break
    private static readonly TimeSpan CycleWindow = TimeSpan.FromHours(16);

    private readonly PomodoroDbContext _db;
    private readonly TimeProvider _time;
    private readonly PomodoroNotifier _notifier;

    public TimerService(PomodoroDbContext db, TimeProvider time, PomodoroNotifier notifier)
    {
        _db = db;
        _time = time;
        _notifier = notifier;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    // ---------- Settings ----------

    public async Task<PomodoroSettings> GetSettingsAsync(string userId)
        => await _db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId)
           ?? new PomodoroSettings { UserId = userId };

    public async Task<PomodoroSettings> UpdateSettingsAsync(string userId, SettingsDto dto)
    {
        var settings = await _db.Settings.FirstOrDefaultAsync(s => s.UserId == userId);
        if (settings is null)
        {
            settings = new PomodoroSettings { UserId = userId };
            _db.Settings.Add(settings);
        }

        settings.FocusMinutes = dto.FocusMinutes;
        settings.ShortBreakMinutes = dto.ShortBreakMinutes;
        settings.LongBreakMinutes = dto.LongBreakMinutes;
        settings.LongBreakEvery = dto.LongBreakEvery;
        settings.AutoStartBreaks = dto.AutoStartBreaks;
        settings.AutoStartFocus = dto.AutoStartFocus;
        settings.DailyGoal = dto.DailyGoal;

        await _db.SaveChangesAsync();
        return settings;
    }

    // ---------- Timer ----------

    public async Task<SessionDto?> GetCurrentAsync(string userId)
        => await ActiveAsync(userId, tracking: false) is { } s ? ToDto(s) : null;

    public async Task<NextSessionDto> GetNextAsync(string userId)
    {
        var settings = await GetSettingsAsync(userId);
        var (type, untilLong) = await SuggestNextAsync(userId, settings);
        return new NextSessionDto(type, MinutesFor(type, settings), untilLong);
    }

    public async Task<SessionDto> StartAsync(string userId, StartSessionDto dto)
    {
        if (await ActiveAsync(userId) is not null)
            throw new TimerConflictException("A session is already running. Pause, complete or cancel it first.");

        var settings = await GetSettingsAsync(userId);
        var type = dto.Type ?? (await SuggestNextAsync(userId, settings)).Type;

        var session = new PomodoroSession
        {
            UserId = userId,
            Type = type,
            PlannedSeconds = (dto.Minutes ?? MinutesFor(type, settings)) * 60,
            StartedAt = Now,
            TaskId = dto.TaskId,
            TaskTitle = dto.TaskTitle?.Trim()
        };
        _db.Sessions.Add(session);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two devices pressed start at the same moment; the unique index let only one through
            throw new TimerConflictException("A session is already running.");
        }

        var result = ToDto(session);
        await _notifier.TimerUpdatedAsync(userId, result);
        return result;
    }

    public Task<SessionDto?> PauseAsync(string userId) => TransitionAsync(userId, s =>
    {
        if (s.Status != SessionStatus.Running) throw new TimerConflictException("The timer is not running.");
        s.Status = SessionStatus.Paused;
        s.PausedAt = Now;
    });

    public Task<SessionDto?> ResumeAsync(string userId) => TransitionAsync(userId, s =>
    {
        if (s.Status != SessionStatus.Paused) throw new TimerConflictException("The timer is not paused.");
        s.PausedSeconds += (int)(Now - s.PausedAt!.Value).TotalSeconds;
        s.PausedAt = null;
        s.Status = SessionStatus.Running;
    });

    /// <summary>Finish now (early finishes still count as completed).</summary>
    public async Task<SessionDto?> CompleteAsync(string userId, string? note)
    {
        var session = await ActiveAsync(userId);
        if (session is null) return null;

        End(session, SessionStatus.Completed, Now, note);
        await _db.SaveChangesAsync();

        var result = ToDto(session);
        await _notifier.SessionCompletedAsync(userId, result);
        await _notifier.TimerUpdatedAsync(userId, null);
        return result;
    }

    public async Task<SessionDto?> CancelAsync(string userId)
    {
        var session = await ActiveAsync(userId);
        if (session is null) return null;

        End(session, SessionStatus.Cancelled, Now, null);
        await _db.SaveChangesAsync();
        await _notifier.TimerUpdatedAsync(userId, null);
        return ToDto(session);
    }

    /// <summary>
    /// Called by <see cref="SessionCompleter"/> for a running session whose time is up.
    /// Returns the completed session and, if auto-start is on, the session started after it.
    /// </summary>
    public async Task<(SessionDto Completed, SessionDto? Next)> AutoCompleteAsync(PomodoroSession session)
    {
        var endedAt = session.StartedAt.AddSeconds(session.PausedSeconds + session.PlannedSeconds);
        End(session, SessionStatus.Completed, endedAt, null);
        await _db.SaveChangesAsync();

        var completed = ToDto(session);
        await _notifier.SessionCompletedAsync(session.UserId, completed);

        var settings = await GetSettingsAsync(session.UserId);
        var (nextType, _) = await SuggestNextAsync(session.UserId, settings);
        var autoStart = nextType == SessionType.Focus ? settings.AutoStartFocus : settings.AutoStartBreaks;

        SessionDto? next = null;
        if (autoStart)
            next = await StartAsync(session.UserId, new StartSessionDto(nextType, TaskId: session.TaskId, TaskTitle: session.TaskTitle));
        else
            await _notifier.TimerUpdatedAsync(session.UserId, null);

        return (completed, next);
    }

    // ---------- History ----------

    public async Task<PagedResult<SessionDto>> QueryAsync(string userId, SessionQueryDto q)
    {
        var sessions = _db.Sessions.Where(s => s.UserId == userId);
        if (q.From is { } from) sessions = sessions.Where(s => s.StartedAt >= from.ToUniversalTime());
        if (q.To is { } to) sessions = sessions.Where(s => s.StartedAt < to.ToUniversalTime());
        if (q.Type is { } type) sessions = sessions.Where(s => s.Type == type);
        if (q.Status is { } status) sessions = sessions.Where(s => s.Status == status);
        if (q.TaskId is { } taskId) sessions = sessions.Where(s => s.TaskId == taskId);

        var total = await sessions.CountAsync();
        var items = await sessions
            .OrderByDescending(s => s.StartedAt)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .AsNoTracking()
            .ToListAsync();

        return new PagedResult<SessionDto>(items.Select(ToDto).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<bool> DeleteAsync(string userId, Guid id)
    {
        var deleted = await _db.Sessions
            .Where(s => s.UserId == userId && s.Id == id && s.Status != SessionStatus.Running && s.Status != SessionStatus.Paused)
            .ExecuteDeleteAsync();
        return deleted > 0;
    }

    // ---------- Helpers ----------

    private async Task<PomodoroSession?> ActiveAsync(string userId, bool tracking = true)
    {
        var query = _db.Sessions.Where(s => s.UserId == userId
                                            && (s.Status == SessionStatus.Running || s.Status == SessionStatus.Paused));
        if (!tracking) query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync();
    }

    private async Task<SessionDto?> TransitionAsync(string userId, Action<PomodoroSession> change)
    {
        var session = await ActiveAsync(userId);
        if (session is null) return null;

        change(session);
        await _db.SaveChangesAsync();

        var result = ToDto(session);
        await _notifier.TimerUpdatedAsync(userId, result);
        return result;
    }

    private static void End(PomodoroSession session, SessionStatus status, DateTimeOffset endedAt, string? note)
    {
        // A paused session ends at the moment it was paused
        if (session.PausedAt is { } pausedAt)
        {
            session.PausedSeconds += (int)(endedAt - pausedAt).TotalSeconds;
            session.PausedAt = null;
        }

        session.Status = status;
        session.EndedAt = endedAt;
        session.ActualSeconds = Math.Min(session.PlannedSeconds, session.ElapsedSeconds(endedAt));
        if (note is not null) session.Note = note.Trim();
    }

    /// <summary>
    /// After a focus session: a break (long after every N focus sessions). After a break, or nothing: focus.
    /// </summary>
    private async Task<(SessionType Type, int FocusUntilLongBreak)> SuggestNextAsync(string userId, PomodoroSettings settings)
    {
        var since = Now - CycleWindow;
        var recent = await _db.Sessions
            .Where(s => s.UserId == userId && s.Status == SessionStatus.Completed && s.EndedAt >= since)
            .OrderByDescending(s => s.EndedAt)
            .Select(s => s.Type)
            .ToListAsync();

        // Focus sessions completed since the last long break
        var focusInCycle = recent.TakeWhile(t => t != SessionType.LongBreak).Count(t => t == SessionType.Focus);
        var untilLong = settings.LongBreakEvery - focusInCycle % settings.LongBreakEvery;

        if (recent.Count == 0 || recent[0] != SessionType.Focus)
            return (SessionType.Focus, untilLong);

        var isLong = focusInCycle > 0 && focusInCycle % settings.LongBreakEvery == 0;
        return (isLong ? SessionType.LongBreak : SessionType.ShortBreak, isLong ? settings.LongBreakEvery : untilLong);
    }

    private static int MinutesFor(SessionType type, PomodoroSettings s) => type switch
    {
        SessionType.ShortBreak => s.ShortBreakMinutes,
        SessionType.LongBreak => s.LongBreakMinutes,
        _ => s.FocusMinutes
    };

    public SessionDto ToDto(PomodoroSession s)
    {
        var now = Now;
        var remaining = s.RemainingSeconds(now);
        return new SessionDto(
            s.Id, s.Type, s.Status, s.PlannedSeconds, s.ElapsedSeconds(now), s.IsActive ? remaining : 0,
            s.StartedAt,
            s.Status == SessionStatus.Running ? now.AddSeconds(remaining) : null,
            s.EndedAt, s.TaskId, s.TaskTitle, s.Note);
    }
}
