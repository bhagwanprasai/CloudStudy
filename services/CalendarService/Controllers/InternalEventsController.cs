using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.Messaging;
using CalendarService.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CalendarService.Controllers;

/// <summary>
/// Service-to-service endpoint for task events. Not exposed through the gateway and not
/// part of the public API (no /api prefix, no JWT): callers authenticate with a shared
/// secret in the X-Internal-Token header.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("internal/task-events")]
public class InternalEventsController : ControllerBase
{
    private readonly TaskEventHandler _handler;
    private readonly string _expectedToken;
    private readonly ILogger<InternalEventsController> _logger;

    public InternalEventsController(TaskEventHandler handler, IConfiguration configuration, ILogger<InternalEventsController> logger)
    {
        _handler = handler;
        _expectedToken = configuration["Internal:Token"]
            ?? throw new InvalidOperationException("Internal:Token is not configured. Set Internal__Token (see appsettings.json).");
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] TaskEventEnvelope envelope, CancellationToken ct)
    {
        if (!TokenMatches(Request.Headers[InternalEventHeaders.Token].ToString()))
        {
            _logger.LogWarning("Rejected task event with a missing or invalid internal token from {RemoteIp}",
                HttpContext.Connection.RemoteIpAddress);
            return Unauthorized();
        }

        // Handler is idempotent (it ignores events older than the last applied one).
        // A failure here returns 5xx so the sender's outbox retries.
        await _handler.HandleAsync(envelope.EventType, envelope.Payload, ct);
        return NoContent();
    }

    private bool TokenMatches(string provided)
    {
        var providedBytes = Encoding.UTF8.GetBytes(provided ?? string.Empty);
        var expectedBytes = Encoding.UTF8.GetBytes(_expectedToken);
        return providedBytes.Length == expectedBytes.Length
               && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }
}
