using BuildingBlocks.Auth;
using BuildingBlocks.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskService.DTOs;
using TaskService.Models;
using TaskService.Services;

namespace TaskService.Controllers;

/// <summary>
/// Service-to-service endpoint used by StudyService to materialize study-review tasks.
/// Authenticated with the shared internal token (no JWT: StudyService acts on behalf
/// of a user id taken from its own authenticated request). Not routed by the gateway.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("internal/tasks")]
public class InternalTasksController : ControllerBase
{
    private readonly TaskItemService _tasks;
    private readonly string _expectedToken;

    public InternalTasksController(TaskItemService tasks, IConfiguration configuration)
    {
        _tasks = tasks;
        _expectedToken = InternalTokenAuth.Require(configuration);
    }

    public sealed record CreateInternalTask(
        string UserId, string Title, string? Description,
        DateTimeOffset? StartDate, DateTimeOffset? DueDate, bool IsAllDay,
        int? EstimatedMinutes, List<string>? Tags);

    public sealed record SetInternalTaskStatus(string UserId, TaskItemStatus Status);

    public sealed record RescheduleInternalTask(string UserId, DateTimeOffset? StartDate, DateTimeOffset? DueDate);

    [HttpPost]
    public async Task<ActionResult<object>> Create(CreateInternalTask dto)
    {
        if (!Authorized()) return Unauthorized();
        var task = await _tasks.CreateAsync(dto.UserId, new CreateTaskDto(
            Title: dto.Title,
            Description: dto.Description,
            StartDate: dto.StartDate,
            DueDate: dto.DueDate,
            IsAllDay: dto.IsAllDay,
            EstimatedMinutes: dto.EstimatedMinutes,
            Tags: dto.Tags));
        return Ok(new { id = task.Id });
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, SetInternalTaskStatus dto)
    {
        if (!Authorized()) return Unauthorized();
        var result = await _tasks.SetStatusAsync(dto.UserId, id, dto.Status);
        return result is null ? NotFound() : NoContent();
    }

    [HttpPatch("{id:guid}/schedule")]
    public async Task<IActionResult> Reschedule(Guid id, RescheduleInternalTask dto)
    {
        if (!Authorized()) return Unauthorized();
        var task = await _tasks.RescheduleAsync(dto.UserId, id,
            new RescheduleTaskDto(dto.StartDate, dto.DueDate));
        return task is null ? NotFound() : NoContent();
    }

    private bool Authorized()
        => InternalTokenAuth.Matches(_expectedToken, Request.Headers[InternalEventHeaders.Token].ToString());
}
