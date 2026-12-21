using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskService.DTOs;
using TaskService.Services;

namespace TaskService.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class TasksController : ControllerBase
{
    private readonly TaskItemService _tasks;

    public TasksController(TaskItemService tasks)
    {
        _tasks = tasks;
    }

    private string UserId => User.GetUserId();

    // ---------- Queries ----------

    [HttpGet]
    public async Task<ActionResult<PagedResult<TaskDto>>> GetAll([FromQuery] TaskQueryDto query)
        => Ok(await _tasks.QueryAsync(UserId, query));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TaskDto>> Get(Guid id)
        => await _tasks.GetAsync(UserId, id) is { } task ? Ok(task) : NotFound();

    /// <summary>Open tasks due today or overdue. <paramref name="tz"/> is an IANA zone, e.g. "Asia/Kathmandu".</summary>
    [HttpGet("today")]
    public async Task<ActionResult<List<TaskDto>>> Today([FromQuery] string? tz)
        => ResolveTimeZone(tz) is { } zone ? Ok(await _tasks.GetTodayAsync(UserId, zone)) : InvalidTimeZone(tz);

    [HttpGet("upcoming")]
    public async Task<ActionResult<List<TaskDto>>> Upcoming([FromQuery] int days = 7, [FromQuery] string? tz = null)
    {
        if (days is < 1 or > 365)
            return ValidationProblem(Problem("days", "Days must be between 1 and 365."));
        return ResolveTimeZone(tz) is { } zone
            ? Ok(await _tasks.GetUpcomingAsync(UserId, days, zone))
            : InvalidTimeZone(tz);
    }

    [HttpGet("overdue")]
    public async Task<ActionResult<PagedResult<TaskDto>>> Overdue([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        => Ok(await _tasks.QueryAsync(UserId, new TaskQueryDto
        {
            Overdue = true, Page = Math.Max(page, 1), PageSize = Math.Clamp(pageSize, 1, 100)
        }));

    [HttpGet("stats")]
    public async Task<ActionResult<TaskStatsDto>> Stats([FromQuery] string? tz)
        => ResolveTimeZone(tz) is { } zone ? Ok(await _tasks.GetStatsAsync(UserId, zone)) : InvalidTimeZone(tz);

    [HttpGet("analytics")]
    public async Task<ActionResult<TaskAnalyticsDto>> Analytics([FromQuery] int days = 30, [FromQuery] string? tz = null)
        => ResolveTimeZone(tz) is { } zone ? Ok(await _tasks.GetAnalyticsAsync(UserId, days, zone)) : InvalidTimeZone(tz);

    [HttpGet("tags")]
    public async Task<ActionResult<List<string>>> Tags()
        => Ok(await _tasks.GetTagsAsync(UserId));

    // ---------- Commands ----------

    [HttpPost]
    public async Task<ActionResult<TaskDto>> Create(CreateTaskDto dto)
        => await Validated(async () =>
        {
            var task = await _tasks.CreateAsync(UserId, dto);
            return CreatedAtAction(nameof(Get), new { id = task.Id }, task);
        });

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TaskDto>> Update(Guid id, UpdateTaskDto dto)
        => await Validated(async () =>
            await _tasks.UpdateAsync(UserId, id, dto) is { } task ? Ok(task) : NotFound());

    /// <summary>Change status. Completing a recurring task returns the next occurrence too.</summary>
    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<CompleteTaskResultDto>> SetStatus(Guid id, UpdateStatusDto dto)
        => await _tasks.SetStatusAsync(UserId, id, dto.Status) is { } result ? Ok(result) : NotFound();

    [HttpPost("{id:guid}/complete")]
    public async Task<ActionResult<CompleteTaskResultDto>> Complete(Guid id)
        => await _tasks.SetStatusAsync(UserId, id, Models.TaskItemStatus.Done) is { } result ? Ok(result) : NotFound();

    [HttpPost("{id:guid}/reopen")]
    public async Task<ActionResult<CompleteTaskResultDto>> Reopen(Guid id)
        => await _tasks.SetStatusAsync(UserId, id, Models.TaskItemStatus.Todo) is { } result ? Ok(result) : NotFound();

    [HttpPatch("{id:guid}/schedule")]
    public async Task<ActionResult<TaskDto>> Reschedule(Guid id, RescheduleTaskDto dto)
        => await Validated(async () =>
            await _tasks.RescheduleAsync(UserId, id, dto) is { } task ? Ok(task) : NotFound());

    [HttpPost("{id:guid}/archive")]
    public async Task<ActionResult<TaskDto>> Archive(Guid id)
        => await _tasks.SetArchivedAsync(UserId, id, true) is { } task ? Ok(task) : NotFound();

    [HttpPost("{id:guid}/unarchive")]
    public async Task<ActionResult<TaskDto>> Unarchive(Guid id)
        => await _tasks.SetArchivedAsync(UserId, id, false) is { } task ? Ok(task) : NotFound();

    [HttpPost("{id:guid}/duplicate")]
    public async Task<ActionResult<TaskDto>> Duplicate(Guid id)
        => await _tasks.DuplicateAsync(UserId, id) is { } task
            ? CreatedAtAction(nameof(Get), new { id = task.Id }, task)
            : NotFound();

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
        => await _tasks.DeleteAsync(UserId, id) ? NoContent() : NotFound();

    // ---------- Subtasks ----------

    [HttpPost("{id:guid}/subtasks")]
    public async Task<ActionResult<TaskDto>> AddSubTask(Guid id, CreateSubTaskDto dto)
        => await _tasks.AddSubTaskAsync(UserId, id, dto) is { } task ? Ok(task) : NotFound();

    [HttpPatch("{id:guid}/subtasks/{subTaskId:guid}")]
    public async Task<ActionResult<TaskDto>> UpdateSubTask(Guid id, Guid subTaskId, UpdateSubTaskDto dto)
        => await _tasks.UpdateSubTaskAsync(UserId, id, subTaskId, dto) is { } task ? Ok(task) : NotFound();

    [HttpDelete("{id:guid}/subtasks/{subTaskId:guid}")]
    public async Task<ActionResult<TaskDto>> DeleteSubTask(Guid id, Guid subTaskId)
        => await _tasks.DeleteSubTaskAsync(UserId, id, subTaskId) is { } task ? Ok(task) : NotFound();

    // ---------- Helpers ----------

    private async Task<ActionResult> Validated(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (TaskValidationException ex)
        {
            return ValidationProblem(Problem(ex.Field, ex.Message));
        }
    }

    private static Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary Problem(string field, string message)
    {
        var state = new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary();
        state.AddModelError(field, message);
        return state;
    }

    private static TimeZoneInfo? ResolveTimeZone(string? tz)
    {
        if (string.IsNullOrWhiteSpace(tz)) return TimeZoneInfo.Utc;
        return TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var zone) ? zone : null;
    }

    private ActionResult InvalidTimeZone(string? tz)
        => ValidationProblem(Problem("tz", $"Unknown time zone '{tz}'. Use an IANA id like 'Asia/Kathmandu'."));
}
