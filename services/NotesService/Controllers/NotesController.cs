using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NotesService.DTOs;
using NotesService.Services;

namespace NotesService.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class NotesController : ControllerBase
{
    private readonly NoteService _notes;

    public NotesController(NoteService notes)
    {
        _notes = notes;
    }

    private string UserId => User.GetUserId();

    /// <summary>List notes. Pinned first, then most recently edited; search results are ranked by relevance.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<NoteDto>>> GetAll([FromQuery] NoteQueryDto query)
        => Ok(await _notes.QueryAsync(UserId, query));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<NoteDto>> Get(Guid id)
        => await _notes.GetAsync(UserId, id) is { } note ? Ok(note) : NotFound();

    [HttpGet("tags")]
    public async Task<ActionResult<List<string>>> Tags()
        => Ok(await _notes.GetTagsAsync(UserId));

    [HttpPost]
    public async Task<ActionResult<NoteDto>> Create(CreateNoteDto dto)
        => await Validated(async () =>
        {
            var note = await _notes.CreateAsync(UserId, dto);
            return CreatedAtAction(nameof(Get), new { id = note.Id }, note);
        });

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<NoteDto>> Update(Guid id, UpdateNoteDto dto)
        => await Validated(async () =>
            await _notes.UpdateAsync(UserId, id, dto) is { } note ? Ok(note) : NotFound());

    [HttpPost("{id:guid}/pin")]
    public async Task<ActionResult<NoteDto>> Pin(Guid id)
        => await _notes.SetPinnedAsync(UserId, id, true) is { } note ? Ok(note) : NotFound();

    [HttpPost("{id:guid}/unpin")]
    public async Task<ActionResult<NoteDto>> Unpin(Guid id)
        => await _notes.SetPinnedAsync(UserId, id, false) is { } note ? Ok(note) : NotFound();

    [HttpPost("{id:guid}/archive")]
    public async Task<ActionResult<NoteDto>> Archive(Guid id)
        => await _notes.SetArchivedAsync(UserId, id, true) is { } note ? Ok(note) : NotFound();

    [HttpPost("{id:guid}/unarchive")]
    public async Task<ActionResult<NoteDto>> Unarchive(Guid id)
        => await _notes.SetArchivedAsync(UserId, id, false) is { } note ? Ok(note) : NotFound();

    [HttpPost("{id:guid}/duplicate")]
    public async Task<ActionResult<NoteDto>> Duplicate(Guid id)
        => await _notes.DuplicateAsync(UserId, id) is { } note
            ? CreatedAtAction(nameof(Get), new { id = note.Id }, note)
            : NotFound();

    /// <summary>Moves the note to trash (kept 30 days). Pass permanent=true, or delete it again from trash, to remove it for good.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool permanent = false)
        => await _notes.DeleteAsync(UserId, id, permanent) ? NoContent() : NotFound();

    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult<NoteDto>> Restore(Guid id)
        => await _notes.RestoreAsync(UserId, id) is { } note ? Ok(note) : NotFound();

    [HttpDelete("trash")]
    public async Task<ActionResult<object>> EmptyTrash()
        => Ok(new { deleted = await _notes.EmptyTrashAsync(UserId) });

    private async Task<ActionResult> Validated(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (NoteValidationException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            return ValidationProblem(ModelState);
        }
    }
}
