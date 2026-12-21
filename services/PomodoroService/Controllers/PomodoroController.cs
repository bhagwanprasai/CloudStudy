using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PomodoroService.DTOs;
using PomodoroService.Models;
using PomodoroService.Services;

namespace PomodoroService.Controllers;

[ApiController]
[Authorize]
[Route("api/pomodoro")]
public class PomodoroController : ControllerBase
{
    private readonly TimerService _timer;
    private readonly StatsService _stats;

    public PomodoroController(TimerService timer, StatsService stats)
    {
        _timer = timer;
        _stats = stats;
    }

    private string UserId => User.GetUserId();

    // ---------- Settings ----------

    [HttpGet("settings")]
    public async Task<ActionResult<SettingsDto>> GetSettings()
        => Ok(ToDto(await _timer.GetSettingsAsync(UserId)));

    [HttpPut("settings")]
    public async Task<ActionResult<SettingsDto>> UpdateSettings(SettingsDto dto)
        => Ok(ToDto(await _timer.UpdateSettingsAsync(UserId, dto)));

    // ---------- Timer ----------

    /// <summary>The running or paused session, or 204 when the timer is idle.</summary>
    [HttpGet("current")]
    public async Task<ActionResult<SessionDto>> Current()
        => await _timer.GetCurrentAsync(UserId) is { } session ? Ok(session) : NoContent();

    /// <summary>What to start next (focus, or a short/long break) based on today's cycle.</summary>
    [HttpGet("next")]
    public async Task<ActionResult<NextSessionDto>> Next()
        => Ok(await _timer.GetNextAsync(UserId));

    [HttpPost("start")]
    public async Task<ActionResult<SessionDto>> Start(StartSessionDto dto)
        => await Guarded(async () => Ok(await _timer.StartAsync(UserId, dto)));

    [HttpPost("pause")]
    public async Task<ActionResult<SessionDto>> Pause()
        => await Guarded(async () => await _timer.PauseAsync(UserId) is { } s ? Ok(s) : NoActiveSession());

    [HttpPost("resume")]
    public async Task<ActionResult<SessionDto>> Resume()
        => await Guarded(async () => await _timer.ResumeAsync(UserId) is { } s ? Ok(s) : NoActiveSession());

    /// <summary>Finish the current session now; it counts as completed.</summary>
    [HttpPost("complete")]
    public async Task<ActionResult<SessionDto>> Complete(EndSessionDto? dto)
        => await _timer.CompleteAsync(UserId, dto?.Note) is { } s ? Ok(s) : NoActiveSession();

    /// <summary>Abandon the current session; it won't count in stats.</summary>
    [HttpPost("cancel")]
    public async Task<ActionResult<SessionDto>> Cancel()
        => await _timer.CancelAsync(UserId) is { } s ? Ok(s) : NoActiveSession();

    // ---------- History & stats ----------

    [HttpGet("sessions")]
    public async Task<ActionResult<PagedResult<SessionDto>>> Sessions([FromQuery] SessionQueryDto query)
        => Ok(await _timer.QueryAsync(UserId, query));

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> DeleteSession(Guid id)
        => await _timer.DeleteAsync(UserId, id) ? NoContent() : NotFound();

    /// <summary>Today, the last <paramref name="days"/> days (in <c>Last7Days</c>), streak and top tasks. <paramref name="tz"/> is an IANA zone, e.g. "Asia/Kathmandu".</summary>
    [HttpGet("stats")]
    public async Task<ActionResult<PomodoroStatsDto>> Stats([FromQuery] string? tz, [FromQuery] int days = 7)
    {
        var zone = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(tz) && !TimeZoneInfo.TryFindSystemTimeZoneById(tz, out zone))
        {
            ModelState.AddModelError("tz", $"Unknown time zone '{tz}'. Use an IANA id like 'Asia/Kathmandu'.");
            return ValidationProblem(ModelState);
        }

        return Ok(await _stats.GetAsync(UserId, zone, days));
    }

    // ---------- Helpers ----------

    private async Task<ActionResult> Guarded(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (TimerConflictException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    private ActionResult NoActiveSession()
        => Problem("No session is running.", statusCode: StatusCodes.Status404NotFound);

    private static SettingsDto ToDto(PomodoroSettings s) => new(
        s.FocusMinutes, s.ShortBreakMinutes, s.LongBreakMinutes, s.LongBreakEvery,
        s.AutoStartBreaks, s.AutoStartFocus, s.DailyGoal);
}
