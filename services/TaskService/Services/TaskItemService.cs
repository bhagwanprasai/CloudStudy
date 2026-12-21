using System.Text.Json;
using BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;
using TaskService.Data;
using TaskService.DTOs;
using TaskService.Models;

namespace TaskService.Services;

public class TaskValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public partial class TaskItemService
{
    private const int MaxTags = 20;
    private const int MaxTagLength = 50;

    private readonly TaskDbContext _db;
    private readonly TimeProvider _time;

    public TaskItemService(TaskDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    // ---------- Queries ----------

    public async Task<PagedResult<TaskDto>> QueryAsync(string userId, TaskQueryDto q)
    {
        await EnsureRoutinesTodayAsync(userId);
        var tasks = UserTasks(userId);

        if (!q.IncludeArchived)
            tasks = tasks.Where(t => !t.IsArchived);
        if (!q.IncludeCompleted)
            tasks = tasks.Where(t => t.Status != TaskItemStatus.Done && t.Status != TaskItemStatus.Cancelled);
        if (q.RoutineOnly)
            tasks = tasks.Where(t => t.RoutineTemplateId != null);
        if (q.Status is { } status)
            tasks = tasks.Where(t => t.Status == status);
        if (q.Priority is { } priority)
            tasks = tasks.Where(t => t.Priority == priority);
        if (!string.IsNullOrWhiteSpace(q.Tag))
        {
            var tag = NormalizeTag(q.Tag);
            tasks = tasks.Where(t => t.Tags.Contains(tag));
        }

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = $"%{q.Search.Trim()}%";
            tasks = tasks.Where(t => EF.Functions.ILike(t.Title, pattern)
                                     || (t.Description != null && EF.Functions.ILike(t.Description, pattern)));
        }

        if (q.DueFrom is { } from)
        {
            var fromUtc = from.ToUniversalTime();
            tasks = tasks.Where(t => t.DueDate >= fromUtc);
        }

        if (q.DueTo is { } to)
        {
            var toUtc = to.ToUniversalTime();
            tasks = tasks.Where(t => t.DueDate <= toUtc);
        }

        if (q.Overdue is { } overdue)
        {
            var now = Now;
            tasks = overdue
                ? tasks.Where(IsOverdueExpr(now))
                : tasks.Where(t => !(t.DueDate < now
                                     && t.Status != TaskItemStatus.Done
                                     && t.Status != TaskItemStatus.Cancelled));
        }

        var total = await tasks.CountAsync();

        var items = await Sort(tasks, q.SortBy, q.Descending)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Include(t => t.SubTasks)
            .AsNoTracking()
            .ToListAsync();

        return new PagedResult<TaskDto>(items.Select(ToDto).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<TaskDto?> GetAsync(string userId, Guid id)
    {
        var task = await FindAsync(userId, id, tracking: false);
        return task is null ? null : ToDto(task);
    }

    // Tasks due today (in the caller's time zone) plus anything overdue
    public async Task<List<TaskDto>> GetTodayAsync(string userId, TimeZoneInfo tz)
    {
        await EnsureRoutinesTodayAsync(userId);
        var (_, endOfToday) = DayBounds(tz);
        var now = Now;

        var items = await OpenTasks(userId)
            .Where(t => t.DueDate < endOfToday || (t.StartDate <= now && t.DueDate == null))
            .OrderBy(t => t.DueDate == null)
            .ThenBy(t => t.DueDate)
            .ThenByDescending(t => t.Priority)
            .Include(t => t.SubTasks)
            .AsNoTracking()
            .ToListAsync();

        return items.Select(ToDto).ToList();
    }

    public async Task<List<TaskDto>> GetUpcomingAsync(string userId, int days, TimeZoneInfo tz)
    {
        var (startOfToday, _) = DayBounds(tz);
        var until = startOfToday.AddDays(days + 1);

        var items = await OpenTasks(userId)
            .Where(t => t.DueDate >= startOfToday && t.DueDate < until)
            .OrderBy(t => t.DueDate)
            .ThenByDescending(t => t.Priority)
            .Include(t => t.SubTasks)
            .AsNoTracking()
            .ToListAsync();

        return items.Select(ToDto).ToList();
    }

    public async Task<TaskStatsDto> GetStatsAsync(string userId, TimeZoneInfo tz)
    {
        var tasks = UserTasks(userId).Where(t => !t.IsArchived);
        var now = Now;
        var (startOfToday, endOfToday) = DayBounds(tz);
        var weekAgo = startOfToday.AddDays(-6);

        var byStatus = await tasks
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count);

        int Count(TaskItemStatus s) => byStatus.GetValueOrDefault(s);

        return new TaskStatsDto(
            Total: byStatus.Values.Sum(),
            Todo: Count(TaskItemStatus.Todo),
            InProgress: Count(TaskItemStatus.InProgress),
            Done: Count(TaskItemStatus.Done),
            Cancelled: Count(TaskItemStatus.Cancelled),
            Overdue: await tasks.CountAsync(IsOverdueExpr(now)),
            DueToday: await tasks.CountAsync(t => t.DueDate >= startOfToday && t.DueDate < endOfToday
                                                                            && t.Status != TaskItemStatus.Done
                                                                            && t.Status != TaskItemStatus.Cancelled),
            CompletedThisWeek: await tasks.CountAsync(t => t.CompletedAt >= weekAgo));
    }

    public async Task<List<string>> GetTagsAsync(string userId)
    {
        return await UserTasks(userId)
            .SelectMany(t => t.Tags)
            .Distinct()
            .OrderBy(tag => tag)
            .ToListAsync();
    }

    // ---------- Commands ----------

    public async Task<TaskDto> CreateAsync(string userId, CreateTaskDto dto)
    {
        if (dto.IsRoutine)
            return await CreateRoutineFromTaskAsync(userId, dto);

        var task = new TaskItem
        {
            UserId = userId,
            Title = dto.Title.Trim(),
            Description = dto.Description?.Trim(),
            Priority = dto.Priority,
            StartDate = dto.StartDate?.ToUniversalTime(),
            DueDate = dto.DueDate?.ToUniversalTime(),
            IsAllDay = dto.IsAllDay,
            EstimatedMinutes = dto.EstimatedMinutes,
            ReminderAt = dto.ReminderAt?.ToUniversalTime(),
            Recurrence = dto.Recurrence,
            RecurrenceInterval = dto.RecurrenceInterval,
            RecurrenceEndDate = dto.RecurrenceEndDate?.ToUniversalTime(),
            Tags = NormalizeTags(dto.Tags),
            SubTasks = (dto.SubTasks ?? [])
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select((s, i) => new SubTask { Title = s.Trim(), Order = i })
                .ToList()
        };
        if (task.Recurrence != RecurrenceFrequency.None)
            task.RecurrenceSeriesId = task.Id;

        ValidateSchedule(task);

        _db.Tasks.Add(task);
        AddEvent(TaskEventTypes.Created, task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    public async Task<TaskDto?> UpdateAsync(string userId, Guid id, UpdateTaskDto dto)
    {
        var task = await FindAsync(userId, id);
        if (task is null) return null;

        var scheduleChanged = task.StartDate != dto.StartDate?.ToUniversalTime()
                              || task.DueDate != dto.DueDate?.ToUniversalTime();

        task.Title = dto.Title.Trim();
        task.Description = dto.Description?.Trim();
        task.Priority = dto.Priority;
        task.StartDate = dto.StartDate?.ToUniversalTime();
        task.DueDate = dto.DueDate?.ToUniversalTime();
        task.IsAllDay = dto.IsAllDay;
        task.EstimatedMinutes = dto.EstimatedMinutes;
        task.ReminderAt = dto.ReminderAt?.ToUniversalTime();
        task.Recurrence = dto.Recurrence;
        task.RecurrenceInterval = dto.RecurrenceInterval;
        task.RecurrenceEndDate = dto.RecurrenceEndDate?.ToUniversalTime();
        if (task.Recurrence != RecurrenceFrequency.None)
            task.RecurrenceSeriesId ??= task.Id;
        task.Tags = NormalizeTags(dto.Tags);

        ValidateSchedule(task);

        // Status goes through the same path as PATCH /status so completion rules stay in one place
        if (dto.Status != task.Status)
            await ApplyStatusAsync(task, dto.Status);

        Touch(task);
        AddEvent(scheduleChanged ? TaskEventTypes.Rescheduled : TaskEventTypes.Updated, task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    public async Task<CompleteTaskResultDto?> SetStatusAsync(string userId, Guid id, TaskItemStatus status)
    {
        var task = await FindAsync(userId, id);
        if (task is null) return null;

        var next = task.Status == status ? null : await ApplyStatusAsync(task, status);
        Touch(task);
        if (status != TaskItemStatus.Done)
            AddEvent(TaskEventTypes.Updated, task);
        await _db.SaveChangesAsync();

        return new CompleteTaskResultDto(ToDto(task), next is null ? null : ToDto(next));
    }

    public async Task<TaskDto?> RescheduleAsync(string userId, Guid id, RescheduleTaskDto dto)
    {
        var task = await FindAsync(userId, id);
        if (task is null) return null;

        var oldDue = task.DueDate;
        task.StartDate = dto.StartDate?.ToUniversalTime();
        task.DueDate = dto.DueDate?.ToUniversalTime();

        // Keep the reminder at the same offset before the due date
        if (task.ReminderAt is { } reminder && oldDue is { } od && task.DueDate is { } nd)
            task.ReminderAt = reminder + (nd - od);

        ValidateSchedule(task);
        Touch(task);
        AddEvent(TaskEventTypes.Rescheduled, task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    public async Task<TaskDto?> SetArchivedAsync(string userId, Guid id, bool archived)
    {
        var task = await FindAsync(userId, id);
        if (task is null) return null;

        task.IsArchived = archived;
        Touch(task);
        AddEvent(TaskEventTypes.Updated, task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    public async Task<TaskDto?> DuplicateAsync(string userId, Guid id)
    {
        var source = await FindAsync(userId, id, tracking: false);
        if (source is null) return null;

        var copy = CloneForNewTask(source);
        copy.Title = Truncate($"{source.Title} (copy)", 200);
        if (copy.Recurrence != RecurrenceFrequency.None)
            copy.RecurrenceSeriesId = copy.Id;

        _db.Tasks.Add(copy);
        AddEvent(TaskEventTypes.Created, copy);
        await _db.SaveChangesAsync();
        return ToDto(copy);
    }

    public async Task<bool> DeleteAsync(string userId, Guid id)
    {
        var task = await FindAsync(userId, id);
        if (task is null) return false;

        // A routine instance is a tombstone when "deleted": hard-removing it would let
        // the materializer resurrect it today. Cancel it instead (row kept, hidden upstream).
        if (task.RoutineTemplateId is not null)
        {
            task.Status = TaskItemStatus.Cancelled;
            task.CompletedAt = null;
            Touch(task);
            AddEvent(TaskEventTypes.Updated, task);
            await _db.SaveChangesAsync();
            return true;
        }

        AddEvent(TaskEventTypes.Deleted, task);
        _db.Tasks.Remove(task);
        await _db.SaveChangesAsync();
        return true;
    }

    // ---------- Subtasks ----------

    public async Task<TaskDto?> AddSubTaskAsync(string userId, Guid taskId, CreateSubTaskDto dto)
    {
        var task = await FindAsync(userId, taskId);
        if (task is null) return null;

        var order = task.SubTasks.Count == 0 ? 0 : task.SubTasks.Max(s => s.Order) + 1;
        var subTask = new SubTask { TaskItemId = task.Id, Title = dto.Title.Trim(), Order = order };
        // Add via the DbSet: a pre-set Guid key reached only through the navigation would be treated as an UPDATE.
        // The tracked parent's SubTasks list is fixed up automatically.
        _db.SubTasks.Add(subTask);
        Touch(task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    public async Task<TaskDto?> UpdateSubTaskAsync(string userId, Guid taskId, Guid subTaskId, UpdateSubTaskDto dto)
    {
        var task = await FindAsync(userId, taskId);
        var subTask = task?.SubTasks.FirstOrDefault(s => s.Id == subTaskId);
        if (task is null || subTask is null) return null;

        if (dto.Title is not null) subTask.Title = dto.Title.Trim();
        if (dto.IsCompleted is { } done) subTask.IsCompleted = done;
        if (dto.Order is { } order) subTask.Order = order;
        Touch(task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    public async Task<TaskDto?> DeleteSubTaskAsync(string userId, Guid taskId, Guid subTaskId)
    {
        var task = await FindAsync(userId, taskId);
        var subTask = task?.SubTasks.FirstOrDefault(s => s.Id == subTaskId);
        if (task is null || subTask is null) return null;

        task.SubTasks.Remove(subTask);
        Touch(task);
        await _db.SaveChangesAsync();
        return ToDto(task);
    }

    // ---------- Helpers ----------

    private IQueryable<TaskItem> UserTasks(string userId) => _db.Tasks.Where(t => t.UserId == userId);

    private IQueryable<TaskItem> OpenTasks(string userId) =>
        UserTasks(userId).Where(t => !t.IsArchived
                                     && t.Status != TaskItemStatus.Done
                                     && t.Status != TaskItemStatus.Cancelled);

    private static System.Linq.Expressions.Expression<Func<TaskItem, bool>> IsOverdueExpr(DateTimeOffset now) =>
        t => t.DueDate < now && t.Status != TaskItemStatus.Done && t.Status != TaskItemStatus.Cancelled;

    private async Task<TaskItem?> FindAsync(string userId, Guid id, bool tracking = true)
    {
        var query = UserTasks(userId).Include(t => t.SubTasks).AsQueryable();
        if (!tracking) query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync(t => t.Id == id);
    }

    private static IQueryable<TaskItem> Sort(IQueryable<TaskItem> tasks, string sortBy, bool desc) =>
        sortBy.ToLowerInvariant() switch
        {
            "priority" => desc
                ? tasks.OrderByDescending(t => t.Priority).ThenBy(t => t.DueDate)
                : tasks.OrderBy(t => t.Priority).ThenBy(t => t.DueDate),
            "createdat" => desc ? tasks.OrderByDescending(t => t.CreatedAt) : tasks.OrderBy(t => t.CreatedAt),
            "updatedat" => desc ? tasks.OrderByDescending(t => t.UpdatedAt) : tasks.OrderBy(t => t.UpdatedAt),
            "title" => desc ? tasks.OrderByDescending(t => t.Title) : tasks.OrderBy(t => t.Title),
            // Default: due date, tasks without one always last
            _ => desc
                ? tasks.OrderBy(t => t.DueDate == null).ThenByDescending(t => t.DueDate)
                : tasks.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate)
        };

    // Returns the next occurrence when completing a recurring task
    private async Task<TaskItem?> ApplyStatusAsync(TaskItem task, TaskItemStatus status)
    {
        task.Status = status;

        if (status != TaskItemStatus.Done)
        {
            task.CompletedAt = null;
            return null;
        }

        task.CompletedAt = Now;
        AddEvent(TaskEventTypes.Completed, task);

        var next = CreateNextOccurrence(task);

        // Completing, reopening and completing again must not spawn a second copy of the next occurrence
        if (next is not null && await _db.Tasks.AnyAsync(t => t.RecurrenceSeriesId == next.RecurrenceSeriesId
                                                              && t.DueDate == next.DueDate
                                                              && t.StartDate == next.StartDate))
            return null;

        if (next is not null)
        {
            _db.Tasks.Add(next);
            AddEvent(TaskEventTypes.Created, next);
        }

        return next;
    }

    private TaskItem? CreateNextOccurrence(TaskItem task)
    {
        if (task.Recurrence == RecurrenceFrequency.None) return null;

        var anchor = task.DueDate ?? task.StartDate;
        if (anchor is null) return null;

        var nextAnchor = Advance(anchor.Value, task.Recurrence, task.RecurrenceInterval);
        if (task.RecurrenceEndDate is { } end && nextAnchor > end) return null;

        var shift = nextAnchor - anchor.Value;
        var next = CloneForNewTask(task);
        next.StartDate = task.StartDate + shift;
        next.DueDate = task.DueDate + shift;
        next.ReminderAt = task.ReminderAt + shift;
        next.RecurrenceSeriesId = task.RecurrenceSeriesId ?? task.Id;
        return next;
    }

    private static DateTimeOffset Advance(DateTimeOffset date, RecurrenceFrequency freq, int interval) =>
        freq switch
        {
            RecurrenceFrequency.Daily => date.AddDays(interval),
            RecurrenceFrequency.Weekly => date.AddDays(7 * interval),
            RecurrenceFrequency.Monthly => date.AddMonths(interval),
            RecurrenceFrequency.Yearly => date.AddYears(interval),
            _ => date
        };

    private static TaskItem CloneForNewTask(TaskItem source) => new()
    {
        UserId = source.UserId,
        Title = source.Title,
        Description = source.Description,
        Priority = source.Priority,
        StartDate = source.StartDate,
        DueDate = source.DueDate,
        IsAllDay = source.IsAllDay,
        EstimatedMinutes = source.EstimatedMinutes,
        ReminderAt = source.ReminderAt,
        Recurrence = source.Recurrence,
        RecurrenceInterval = source.RecurrenceInterval,
        RecurrenceEndDate = source.RecurrenceEndDate,
        Tags = [.. source.Tags],
        SubTasks = source.SubTasks
            .OrderBy(s => s.Order)
            .Select(s => new SubTask { Title = s.Title, Order = s.Order })
            .ToList()
    };

    private static void ValidateSchedule(TaskItem task)
    {
        if (task.StartDate is { } start && task.DueDate is { } due && due < start)
            throw new TaskValidationException(nameof(TaskItem.DueDate), "Due date cannot be before the start date.");

        if (task.Recurrence != RecurrenceFrequency.None)
        {
            if (task.DueDate is null && task.StartDate is null)
                throw new TaskValidationException(nameof(TaskItem.Recurrence),
                    "A recurring task needs a start or due date to repeat from.");
            if (task.RecurrenceInterval < 1)
                throw new TaskValidationException(nameof(TaskItem.RecurrenceInterval),
                    "Recurrence interval must be at least 1.");
        }
    }

    private void Touch(TaskItem task) => task.UpdatedAt = Now;

    private void AddEvent(string type, TaskItem task)
    {
        var payload = new TaskEventPayload(
            task.Id, task.UserId, task.Title, task.Status.ToString(), task.Priority.ToString(),
            task.StartDate, task.DueDate, task.IsAllDay, task.EstimatedMinutes, task.IsArchived, Now, task.Tags);

        _db.OutboxMessages.Add(new OutboxMessage
        {
            Type = type,
            Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            OccurredAt = Now
        });
    }

    private (DateTimeOffset Start, DateTimeOffset End) DayBounds(TimeZoneInfo tz)
    {
        var localNow = TimeZoneInfo.ConvertTime(Now, tz);
        var localMidnight = new DateTimeOffset(localNow.Date, localNow.Offset);
        var start = localMidnight.ToUniversalTime();
        return (start, start.AddDays(1));
    }

    private static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        var result = (tags ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(NormalizeTag)
            .Distinct()
            .ToList();

        if (result.Count > MaxTags)
            throw new TaskValidationException(nameof(TaskItem.Tags), $"A task can have at most {MaxTags} tags.");
        if (result.Any(t => t.Length > MaxTagLength))
            throw new TaskValidationException(nameof(TaskItem.Tags), $"Tags can be at most {MaxTagLength} characters.");
        return result;
    }

    private static string NormalizeTag(string tag) => tag.Trim().ToLowerInvariant();

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private TaskDto ToDto(TaskItem t) => new(
        t.Id, t.Title, t.Description, t.Status, t.Priority,
        t.StartDate, t.DueDate, t.IsAllDay, t.EstimatedMinutes, t.ReminderAt,
        t.Recurrence, t.RecurrenceInterval, t.RecurrenceEndDate, t.RecurrenceSeriesId,
        t.RoutineTemplateId, t.RoutineDate,
        t.Tags,
        t.SubTasks.OrderBy(s => s.Order).Select(s => new SubTaskDto(s.Id, s.Title, s.IsCompleted, s.Order)).ToList(),
        IsOverdue: t.DueDate < Now && t.Status is not (TaskItemStatus.Done or TaskItemStatus.Cancelled),
        t.IsArchived, t.CompletedAt, t.CreatedAt, t.UpdatedAt);
}