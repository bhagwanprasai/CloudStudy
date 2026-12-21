using BuildingBlocks.Auth;
using CalendarService.DTOs;
using CalendarService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CalendarService.Controllers;

[ApiController]
[Authorize]
[Route("api/calendar")]
public class CalendarController : ControllerBase
{
    private readonly EventService _events;

    public CalendarController(EventService events)
    {
        _events = events;
    }

    private string UserId => User.GetUserId();

    /// <summary>
    /// Every occurrence overlapping [from, to) (max 366 days), recurring events expanded.
    /// Includes tasks synced from TaskService unless includeTasks=false.
    /// </summary>
    [HttpGet("events")]
    public async Task<ActionResult<List<OccurrenceDto>>> Range(
        [FromQuery] DateTimeOffset from, [FromQuery] DateTimeOffset to, [FromQuery] bool includeTasks = true)
        => await Validated(async () => Ok(await _events.GetOccurrencesAsync(UserId, from, to, includeTasks)));

    [HttpGet("events/{id:guid}")]
    public async Task<ActionResult<EventDto>> Get(Guid id)
        => await _events.GetAsync(UserId, id) is { } ev ? Ok(ev) : NotFound();

    /// <summary>The next N days grouped by local date. <paramref name="tz"/> is an IANA zone, e.g. "Asia/Kathmandu".</summary>
    [HttpGet("agenda")]
    public async Task<ActionResult<List<AgendaDayDto>>> Agenda([FromQuery] int days = 7, [FromQuery] string? tz = null)
    {
        if (days is < 1 or > 90)
            return Invalid("days", "Days must be between 1 and 90.");
        return ResolveTimeZone(tz) is { } zone
            ? Ok(await _events.GetAgendaAsync(UserId, days, zone))
            : InvalidTimeZone(tz);
    }

    /// <summary>Overlapping timed events (all-day items are ignored).</summary>
    [HttpGet("conflicts")]
    public async Task<ActionResult<List<ConflictDto>>> Conflicts([FromQuery] DateTimeOffset from, [FromQuery] DateTimeOffset to)
        => await Validated(async () => Ok(await _events.GetConflictsAsync(UserId, from, to)));

    /// <summary>Free gaps of at least durationMinutes on a local date between dayStart and dayEnd.</summary>
    [HttpGet("free-slots")]
    public async Task<ActionResult<List<TimeSlotDto>>> FreeSlots(
        [FromQuery] DateOnly date,
        [FromQuery] int durationMinutes = 30,
        [FromQuery] TimeOnly? dayStart = null,
        [FromQuery] TimeOnly? dayEnd = null,
        [FromQuery] string? tz = null)
    {
        if (durationMinutes is < 5 or > 24 * 60)
            return Invalid("durationMinutes", "Duration must be between 5 and 1440 minutes.");
        if (ResolveTimeZone(tz) is not { } zone)
            return InvalidTimeZone(tz);

        return await Validated(async () => Ok(await _events.GetFreeSlotsAsync(
            UserId, date, dayStart ?? new TimeOnly(9, 0), dayEnd ?? new TimeOnly(17, 0), durationMinutes, zone)));
    }

    /// <summary>Download the next N days as an .ics file (import into Google Calendar, Apple Calendar, Thunderbird, …).</summary>
    [HttpGet("export.ics")]
    public async Task<IActionResult> ExportIcs([FromQuery] int days = 30)
    {
        if (days is < 1 or > 366)
            return Invalid("days", "Days must be between 1 and 366.");
        var ics = await _events.ExportIcsAsync(UserId, days);
        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", "productivity-suite.ics");
    }

    [HttpPost("events")]
    public async Task<ActionResult<EventDto>> Create(CreateEventDto dto)
        => await Validated(async () =>
        {
            var ev = await _events.CreateAsync(UserId, dto);
            return CreatedAtAction(nameof(Get), new { id = ev.Id }, ev);
        });

    /// <summary>Edit a manual event. Task entries return 409; reschedule the task instead.</summary>
    [HttpPut("events/{id:guid}")]
    public async Task<ActionResult<EventDto>> Update(Guid id, UpdateEventDto dto)
        => await Validated(async () =>
            await _events.UpdateAsync(UserId, id, dto) is { } ev ? Ok(ev) : NotFound());

    [HttpDelete("events/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
        => await Validated(async () => await _events.DeleteAsync(UserId, id) ? NoContent() : NotFound());

    // ---------- Helpers ----------

    private async Task<ActionResult> Validated(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (CalendarValidationException ex)
        {
            return Invalid(ex.Field, ex.Message);
        }
        catch (TaskOwnedEventException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }

    private ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }

    private static TimeZoneInfo? ResolveTimeZone(string? tz)
    {
        if (string.IsNullOrWhiteSpace(tz)) return TimeZoneInfo.Utc;
        return TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var zone) ? zone : null;
    }

    private ActionResult InvalidTimeZone(string? tz)
        => Invalid("tz", $"Unknown time zone '{tz}'. Use an IANA id like 'Asia/Kathmandu'.");
}
