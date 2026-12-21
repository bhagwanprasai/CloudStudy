using System.Text.Json;
using BuildingBlocks.Auth;
using BuildingBlocks.Contracts;
using BuildingBlocks.Messaging;
using CalendarService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CalendarService.Controllers;

/// <summary>
/// Generic service-to-service endpoint for module calendar mirrors (study, workout).
/// Same contract as /internal/task-events: shared-secret header, idempotent handler,
/// 5xx on failure so the sender's outbox retries.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("internal/calendar-events")]
public class InternalCalendarEventsController : ControllerBase
{
    private readonly CalendarEventHandler _handler;
    private readonly string _expectedToken;
    private readonly ILogger<InternalCalendarEventsController> _logger;

    public InternalCalendarEventsController(
        CalendarEventHandler handler, IConfiguration configuration, ILogger<InternalCalendarEventsController> logger)
    {
        _handler = handler;
        _expectedToken = InternalTokenAuth.Require(configuration);
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] OutboxEnvelope envelope, CancellationToken ct)
    {
        if (!InternalTokenAuth.Matches(_expectedToken, Request.Headers[InternalEventHeaders.Token].ToString()))
        {
            _logger.LogWarning("Rejected calendar event with a missing or invalid internal token from {RemoteIp}",
                HttpContext.Connection.RemoteIpAddress);
            return Unauthorized();
        }

        // OutboxEnvelope carries opaque JSON; materialize the typed payload here.
        var payload = envelope.Payload.Deserialize<CalendarSyncPayload>(
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        if (payload is null) return BadRequest("Empty calendar event payload");

        await _handler.HandleAsync(envelope.EventType, payload, ct);
        return NoContent();
    }
}
