using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StudyService.DTOs;
using StudyService.Services;

namespace StudyService.Controllers;

[ApiController]
[Authorize]
[Route("api/study")]
public class StudyController : ControllerBase
{
    private readonly StudyTrackerService _study;

    public StudyController(StudyTrackerService study)
    {
        _study = study;
    }

    private string UserId => User.GetUserId();

    // ---------- Subjects ----------

    [HttpGet("subjects")]
    public async Task<ActionResult<List<SubjectDto>>> Subjects()
        => Ok(await _study.GetSubjectsAsync(UserId));

    [HttpPost("subjects")]
    public async Task<ActionResult<SubjectDto>> CreateSubject(CreateSubjectDto dto)
        => Ok(await _study.CreateSubjectAsync(UserId, dto));

    [HttpPut("subjects/{id:guid}")]
    public async Task<ActionResult<SubjectDto>> UpdateSubject(Guid id, UpdateSubjectDto dto)
        => await _study.UpdateSubjectAsync(UserId, id, dto) is { } subject ? Ok(subject) : NotFound();

    [HttpDelete("subjects/{id:guid}")]
    public async Task<IActionResult> DeleteSubject(Guid id)
        => await _study.DeleteSubjectAsync(UserId, id) ? NoContent() : NotFound();

    // ---------- Review cards ----------

    [HttpGet("cards")]
    public async Task<ActionResult<List<ReviewCardDto>>> Cards([FromQuery] bool dueOnly = false)
        => Ok(await _study.GetCardsAsync(UserId, dueOnly));

    [HttpPost("cards")]
    public async Task<ActionResult<ReviewCardDto>> CreateCard(CreateReviewCardDto dto)
        => Ok(await _study.CreateCardAsync(UserId, dto));

    [HttpPost("cards/{id:guid}/grade")]
    public async Task<ActionResult<ReviewCardDto>> GradeCard(Guid id, GradeReviewDto dto)
        => await Validated(async () =>
            await _study.GradeCardAsync(UserId, id, dto.Grade) is { } card ? Ok(card) : NotFound());

    [HttpDelete("cards/{id:guid}")]
    public async Task<IActionResult> DeleteCard(Guid id)
        => await _study.DeleteCardAsync(UserId, id) ? NoContent() : NotFound();

    // ---------- Session log ----------

    [HttpGet("sessions")]
    public async Task<ActionResult<List<StudySessionDto>>> Sessions()
        => Ok(await _study.GetSessionsAsync(UserId));

    [HttpPost("sessions")]
    public async Task<ActionResult<StudySessionDto>> CreateSession(CreateStudySessionDto dto)
        => Ok(await _study.CreateSessionAsync(UserId, dto));

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> DeleteSession(Guid id)
        => await _study.DeleteSessionAsync(UserId, id) ? NoContent() : NotFound();

    [HttpGet("stats")]
    public async Task<ActionResult<StudyStatsDto>> Stats([FromQuery] string? tz = null)
    {
        var zone = !string.IsNullOrWhiteSpace(tz) && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var found)
            ? found
            : TimeZoneInfo.Utc;
        return Ok(await _study.GetStatsAsync(UserId, zone));
    }

    [HttpGet("analytics")]
    public async Task<ActionResult<StudyAnalyticsDto>> Analytics(
        [FromQuery] int days = 30, [FromQuery] string? tz = null)
    {
        var zone = !string.IsNullOrWhiteSpace(tz) && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var found)
            ? found
            : TimeZoneInfo.Utc;
        return Ok(await _study.GetAnalyticsAsync(UserId, days, zone));
    }

    private async Task<ActionResult> Validated(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (StudyValidationException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            return ValidationProblem(ModelState);
        }
    }
}
