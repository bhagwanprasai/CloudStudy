using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WorkoutService.DTOs;
using WorkoutService.Models;
using WorkoutService.Services;

namespace WorkoutService.Controllers;

[ApiController]
[Authorize]
[Route("api/workout")]
public class WorkoutController : ControllerBase
{
    private readonly WorkoutTrackerService _workouts;

    public WorkoutController(WorkoutTrackerService workouts)
    {
        _workouts = workouts;
    }

    private string UserId => User.GetUserId();

    // ---------- Exercise library ----------

    [HttpGet("exercises")]
    public async Task<ActionResult<List<ExerciseDto>>> Exercises()
        => Ok(await _workouts.GetExercisesAsync(UserId));

    [HttpPost("exercises")]
    public async Task<ActionResult<ExerciseDto>> CreateExercise(CreateExerciseDto dto)
        => Ok(await _workouts.CreateExerciseAsync(UserId, dto));

    [HttpDelete("exercises/{id:guid}")]
    public async Task<IActionResult> DeleteExercise(Guid id)
        => await _workouts.DeleteExerciseAsync(UserId, id) ? NoContent() : NotFound();

    // ---------- Templates ----------

    [HttpGet("templates")]
    public async Task<ActionResult<List<WorkoutTemplateDto>>> Templates()
        => Ok(await _workouts.GetTemplatesAsync(UserId));

    [HttpPost("templates")]
    public async Task<ActionResult<WorkoutTemplateDto>> CreateTemplate(CreateTemplateDto dto)
        => Ok(await _workouts.CreateTemplateAsync(UserId, dto));

    [HttpPut("templates/{id:guid}")]
    public async Task<ActionResult<WorkoutTemplateDto>> UpdateTemplate(Guid id, CreateTemplateDto dto)
        => await _workouts.UpdateTemplateAsync(UserId, id, dto) is { } template ? Ok(template) : NotFound();

    [HttpDelete("templates/{id:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid id)
        => await _workouts.DeleteTemplateAsync(UserId, id) ? NoContent() : NotFound();

    // ---------- Sessions ----------

    [HttpGet("sessions")]
    public async Task<ActionResult<List<WorkoutSessionDto>>> Sessions(
        [FromQuery] WorkoutSessionStatus? status = null)
        => Ok(await _workouts.GetSessionsAsync(UserId, status));

    [HttpPost("sessions")]
    public async Task<ActionResult<WorkoutSessionDto>> CreateSession(CreateSessionDto dto)
        => Ok(await _workouts.CreateSessionAsync(UserId, dto));

    [HttpPost("sessions/from-template")]
    public async Task<ActionResult<WorkoutSessionDto>> ScheduleFromTemplate(ScheduleFromTemplateDto dto)
        => await _workouts.ScheduleFromTemplateAsync(UserId, dto) is { } session
            ? Ok(session)
            : NotFound();

    [HttpPost("sessions/{id:guid}/complete")]
    public async Task<ActionResult<WorkoutSessionDto>> Complete(Guid id, CompleteSessionDto dto)
        => await _workouts.CompleteSessionAsync(UserId, id, dto) is { } session ? Ok(session) : NotFound();

    [HttpPost("sessions/{id:guid}/skip")]
    public async Task<ActionResult<WorkoutSessionDto>> Skip(Guid id)
        => await _workouts.SkipSessionAsync(UserId, id) is { } session ? Ok(session) : NotFound();

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> DeleteSession(Guid id)
        => await _workouts.DeleteSessionAsync(UserId, id) ? NoContent() : NotFound();

    [HttpGet("stats")]
    public async Task<ActionResult<WorkoutStatsDto>> Stats()
        => Ok(await _workouts.GetStatsAsync(UserId));

    [HttpGet("analytics")]
    public async Task<ActionResult<WorkoutAnalyticsDto>> Analytics(
        [FromQuery] int days = 30, [FromQuery] string? tz = null)
    {
        var zone = !string.IsNullOrWhiteSpace(tz) && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var found)
            ? found
            : TimeZoneInfo.Utc;
        return Ok(await _workouts.GetAnalyticsAsync(UserId, days, zone));
    }
}
