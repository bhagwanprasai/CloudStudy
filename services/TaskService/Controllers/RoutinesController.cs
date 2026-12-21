using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskService.DTOs;
using TaskService.Services;

namespace TaskService.Controllers;

[ApiController]
[Authorize]
[Route("api/tasks/routines")]
public class RoutinesController : ControllerBase
{
    private readonly TaskItemService _tasks;

    public RoutinesController(TaskItemService tasks)
    {
        _tasks = tasks;
    }

    private string UserId => User.GetUserId();

    [HttpGet]
    public async Task<ActionResult<List<RoutineDto>>> GetAll()
        => Ok(await _tasks.GetRoutinesAsync(UserId));

    [HttpPost]
    public async Task<ActionResult<RoutineDto>> Create(CreateRoutineDto dto)
        => await Validated(async () => Ok(await _tasks.CreateRoutineAsync(UserId, dto)));

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RoutineDto>> Update(Guid id, UpdateRoutineDto dto)
        => await Validated(async () =>
            await _tasks.UpdateRoutineAsync(UserId, id, dto) is { } routine ? Ok(routine) : NotFound());

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
        => await _tasks.DeleteRoutineAsync(UserId, id) ? NoContent() : NotFound();

    private async Task<ActionResult> Validated(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (TaskValidationException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            return ValidationProblem(ModelState);
        }
    }
}
