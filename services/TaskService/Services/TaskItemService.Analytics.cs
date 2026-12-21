using Microsoft.EntityFrameworkCore;
using TaskService.DTOs;
using TaskService.Models;

namespace TaskService.Services;

public partial class TaskItemService
{
    public async Task<TaskAnalyticsDto> GetAnalyticsAsync(string userId, int days, TimeZoneInfo tz)
    {
        var clampedDays = Math.Clamp(days, 1, 90);

        var localNow = TimeZoneInfo.ConvertTime(Now, tz);
        var today = DateOnly.FromDateTime(localNow.Date);
        var windowStart = today.AddDays(-(clampedDays - 1));

        var tasks = await UserTasks(userId)
            .AsNoTracking()
            .Select(t => new
            {
                t.CreatedAt,
                t.CompletedAt,
                t.DueDate,
                t.Status,
                t.Priority,
                t.Tags
            })
            .ToListAsync();

        var dates = Enumerable.Range(0, clampedDays)
            .Select(i => windowStart.AddDays(i))
            .ToList();
        var indexByDate = dates
            .Select((date, i) => (date, i))
            .ToDictionary(x => x.date, x => x.i);
        var createdByDay = new int[clampedDays];
        var completedByDay = new int[clampedDays];

        var createdInWindow = 0;
        var completedInWindow = 0;
        var onTimeCompleted = 0;
        var lateCompleted = 0;
        var completedInWindowTasks = new List<(DateTimeOffset CompletedAt, List<string> Tags)>();

        // ByPriority is all-time: Todo counts Todo + InProgress, Done counts Done.
        var todoByPriority = new Dictionary<TaskPriority, int>();
        var doneByPriority = new Dictionary<TaskPriority, int>();

        foreach (var task in tasks)
        {
            if (task.Status is TaskItemStatus.Todo or TaskItemStatus.InProgress)
                todoByPriority[task.Priority] = todoByPriority.GetValueOrDefault(task.Priority) + 1;
            else if (task.Status == TaskItemStatus.Done)
                doneByPriority[task.Priority] = doneByPriority.GetValueOrDefault(task.Priority) + 1;

            var createdLocalDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(task.CreatedAt, tz).Date);
            if (indexByDate.TryGetValue(createdLocalDate, out var createdIndex))
            {
                createdByDay[createdIndex]++;
                createdInWindow++;
            }

            if (task.Status != TaskItemStatus.Done || task.CompletedAt is null)
                continue;

            var completedAt = task.CompletedAt.Value;
            var completedLocalDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(completedAt, tz).Date);
            if (!indexByDate.TryGetValue(completedLocalDate, out var completedIndex))
                continue;

            completedByDay[completedIndex]++;
            completedInWindow++;
            completedInWindowTasks.Add((completedAt, task.Tags));

            if (task.DueDate is null || completedAt <= task.DueDate.Value)
                onTimeCompleted++;
            else
                lateCompleted++;
        }

        var daily = dates
            .Select((date, i) => new DayCountDto(date, createdByDay[i], completedByDay[i]))
            .ToList();

        var byPriority = Enum.GetValues<TaskPriority>()
            .Select(p => new PriorityCountDto(
                p.ToString(),
                todoByPriority.GetValueOrDefault(p),
                doneByPriority.GetValueOrDefault(p)))
            .ToList();

        var byTag = completedInWindowTasks
            .SelectMany(t => t.Tags)
            .GroupBy(tag => tag)
            .Select(g => new TagCountDto(g.Key, g.Count()))
            .OrderByDescending(t => t.Completed)
            .ThenBy(t => t.Tag, StringComparer.Ordinal)
            .Take(10)
            .ToList();

        return new TaskAnalyticsDto(
            clampedDays,
            daily,
            completedInWindow,
            createdInWindow,
            onTimeCompleted,
            lateCompleted,
            byPriority,
            byTag);
    }
}
