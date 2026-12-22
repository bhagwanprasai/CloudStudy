using BuildingBlocks.Auth;
using CalendarService.DTOs;
using CalendarService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CalendarService.Controllers;

/// <summary>
/// External calendar connections (Google/Microsoft OAuth, CalDAV) plus the ICS
/// subscription feed and ICS import. The OAuth callback is public (the provider
/// redirects the browser there) but bound to a user by the HMAC-signed state.
/// </summary>
[ApiController]
[Route("api/calendar")]
public class ConnectionsController(
    ExternalSyncService sync,
    IConfiguration config,
    ILogger<ConnectionsController> logger) : ControllerBase
{
    private string UserId => User.GetUserId();
    // Behind the gateway the internal Host is calendar-service:8080; the public
    // host arrives in X-Forwarded-Host (YARP forwards it). OAuth redirect URIs
    // and feed URLs must use the public host or providers/browsers reject them.
    private string BaseUrl
    {
        get
        {
            var host = Request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? Request.Host.ToString();
            var proto = Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? Request.Scheme;
            return $"{proto}://{host}";
        }
    }

    [Authorize]
    [HttpGet("connections")]
    public async Task<ActionResult<List<ConnectionStatusDto>>> Statuses()
        => Ok(await sync.GetStatusesAsync(UserId));

    [Authorize]
    [HttpPost("connections/{provider}/start")]
    public ActionResult<StartOAuthResponseDto> Start(string provider)
    {
        provider = NormalizeProvider(provider);
        try
        {
            return Ok(new StartOAuthResponseDto(sync.StartOAuth(UserId, provider, BaseUrl)));
        }
        catch (InvalidOperationException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [AllowAnonymous]
    [HttpGet("connections/{provider}/callback")]
    public async Task<IActionResult> Callback(string provider, [FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
    {
        provider = NormalizeProvider(provider);
        if (!string.IsNullOrEmpty(error) || string.IsNullOrWhiteSpace(code))
            return Redirect("/calendar?connect_error=1");
        var userId = OAuthState.Validate(state, provider, config);
        if (userId is null) return Redirect("/calendar?connect_error=1");
        try
        {
            await sync.CompleteOAuthAsync(userId, provider, code, sync.RedirectUriFor(provider, BaseUrl), HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "{Provider} OAuth callback exchange failed", provider);
            return Redirect("/calendar?connect_error=1");
        }
        return Redirect($"/calendar?connected={provider.ToLowerInvariant()}");
    }

    [Authorize]
    [HttpPost("connections/{provider}/sync")]
    public async Task<IActionResult> SyncNow(string provider)
    {
        provider = NormalizeProvider(provider);
        var conn = await sync.GetStatusesAsync(UserId);
        if (!conn.Any(c => c.Provider == provider && c.Connected))
            return NotFound("Not connected");
        try
        {
            var connections = await sync.ListConnectionsAsync(UserId);
            var target = connections.First(c => c.Provider == provider);
            await sync.SyncConnectionAsync(target);
            return NoContent();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
        }
    }

    [Authorize]
    [HttpDelete("connections/{provider}")]
    public async Task<IActionResult> Disconnect(string provider)
        => await sync.DisconnectAsync(UserId, NormalizeProvider(provider)) ? NoContent() : NotFound();

    [Authorize]
    [HttpPost("connections/caldav")]
    public async Task<ActionResult<List<ConnectionStatusDto>>> ConnectCalDav(CalDavConnectDto dto)
    {
        try
        {
            await sync.ConnectCalDavAsync(UserId, dto.ServerUrl, dto.Username, dto.Password, HttpContext.RequestAborted);
            return Ok(await sync.GetStatusesAsync(UserId));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Problem($"CalDAV connection failed: {ex.Message}", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    // ---------- ICS feed ----------

    [Authorize]
    [HttpPost("feed-token")]
    public async Task<ActionResult<FeedTokenDto>> CreateFeedToken()
    {
        var token = await sync.CreateOrRotateFeedTokenAsync(UserId);
        return Ok(new FeedTokenDto(token, $"{BaseUrl}/feed/{token}.ics"));
    }

    [Authorize]
    [HttpDelete("feed-token")]
    public async Task<IActionResult> RevokeFeedToken()
        => await sync.RevokeFeedTokenAsync(UserId) ? NoContent() : NotFound();

    // ---------- ICS import ----------

    [Authorize]
    [HttpPost("import")]
    public async Task<ActionResult<ImportResultDto>> Import(ImportIcsDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Ics) || dto.Ics.Length > 2_000_000)
            return Problem("ICS payload is missing or too large (max 2 MB).", statusCode: StatusCodes.Status400BadRequest);
        var (imported, skipped) = await sync.ImportIcsAsync(UserId, dto.Ics);
        return Ok(new ImportResultDto(imported, skipped));
    }

    private static string NormalizeProvider(string provider) => provider.ToLowerInvariant() switch
    {
        "google" => "Google",
        "microsoft" => "Microsoft",
        "caldav" => "CalDAV",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown provider"),
    };
}

/// <summary>Public subscription feed: any calendar app can poll this URL.</summary>
[ApiController]
[AllowAnonymous]
[Route("feed")]
public class FeedController(ExternalSyncService sync, EventService events) : ControllerBase
{
    [HttpGet("{token}.ics")]
    public async Task<IActionResult> Get(string token)
    {
        var userId = await sync.ResolveFeedUserAsync(token);
        if (userId is null) return NotFound();
        var ics = await events.ExportIcsAsync(userId, 90);
        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8");
    }
}
