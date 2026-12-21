using Microsoft.EntityFrameworkCore;
using PomodoroService.Data;
using PomodoroService.DTOs;
using PomodoroService.Models;

namespace PomodoroService.Services;

public class StatsService
{
    private readonly PomodoroDbContext _db;
    private readonly TimeProvider _time;
    private readonly TimerService _timer;

    public StatsService(PomodoroDbContext db, TimeProvider time, TimerService timer)
    {
        _db = db;
        _time = time;
        _timer = timer;
    }

    public async Task<PomodoroStatsDto> GetAsync(string userId, TimeZoneInfo tz, int days = 7)
    {
        days = Math.Clamp(days, 1, 90);
        var settings = await _timer.GetSettingsAsync(userId);
        var focus = _db.Sessions.Where(s => s.UserId == userId
                                            && s.Type == SessionType.Focus
                                            && s.Status == SessionStatus.Completed);

        var totals = await focus
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Seconds = g.Sum(s => s.ActualSeconds) })
            .FirstOrDefaultAsync();

        // Pull the last year's completed focus sessions once; per-day bucketing needs the user's time zone
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), tz).DateTime);
        var since = _time.GetUtcNow().AddDays(-366);
        var recent = await focus
            .Where(s => s.EndedAt >= since)
            .Select(s => new { s.EndedAt, s.ActualSeconds, s.TaskId, s.TaskTitle })
            .ToListAsync();

        var byDay = recent
            .GroupBy(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.EndedAt!.Value, tz).DateTime))
            .ToDictionary(g => g.Key, g => (Count: g.Count(), Seconds: g.Sum(s => s.ActualSeconds)));

        var todayStats = byDay.GetValueOrDefault(today);

        var daily = Enumerable.Range(0, days)
            .Select(i => today.AddDays(i - (days - 1)))
            .Select(d =>
            {
                var day = byDay.GetValueOrDefault(d);
                return new DailyFocusDto(d, day.Count, day.Seconds / 60);
            })
            .ToList();

        // WeekFocusMinutes keeps its original meaning (last 7 days) regardless of the daily window length.
        var weekFocusMinutes = Enumerable.Range(0, 7)
            .Select(i => today.AddDays(i - 6))
            .Sum(d => byDay.GetValueOrDefault(d).Seconds / 60);

        // A streak still counts today even if no session has finished yet today
        var streak = 0;
        for (var d = byDay.ContainsKey(today) ? today : today.AddDays(-1); byDay.ContainsKey(d); d = d.AddDays(-1))
            streak++;

        var topTasks = recent
            .Where(s => s.TaskId is not null)
            .GroupBy(s => s.TaskId!.Value)
            .Select(g => new TaskFocusDto(
                g.Key,
                g.Select(s => s.TaskTitle).LastOrDefault(t => t is not null),
                g.Count(),
                g.Sum(s => s.ActualSeconds) / 60))
            .OrderByDescending(t => t.FocusMinutes)
            .Take(5)
            .ToList();

        return new PomodoroStatsDto(
            TodayFocusSessions: todayStats.Count,
            TodayFocusMinutes: todayStats.Seconds / 60,
            DailyGoal: settings.DailyGoal,
            TodayGoalProgress: Math.Round(Math.Min(1.0, todayStats.Count / (double)settings.DailyGoal), 2),
            WeekFocusMinutes: weekFocusMinutes,
            CurrentStreakDays: streak,
            TotalFocusSessions: totals?.Count ?? 0,
            TotalFocusMinutes: (totals?.Seconds ?? 0) / 60,
            Last7Days: daily,
            TopTasks: topTasks);
    }
}
