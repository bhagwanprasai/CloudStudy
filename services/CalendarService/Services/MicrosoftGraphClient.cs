using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CalendarService.Models;

namespace CalendarService.Services;

/// <summary>Microsoft Graph calendar client (OAuth2 v2.0). Window pulls are full
/// (no delta tokens in v1); events outside the window are filtered client-side.</summary>
public class MicrosoftGraphClient(IHttpClientFactory httpFactory, IConfiguration config) : IExternalCalendarClient
{
    public string Provider => "Microsoft";

    private string ClientId => config["Microsoft:ClientId"] ?? string.Empty;
    private string ClientSecret => config["Microsoft:ClientSecret"] ?? string.Empty;
    private string ApiBase => (config["Microsoft:ApiBaseUrl"] ?? "https://graph.microsoft.com/v1.0").TrimEnd('/');
    private string Authority => (config["Microsoft:Authority"] ?? "https://login.microsoftonline.com/common/oauth2/v2.0").TrimEnd('/');
    public bool Configured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    private const string Scope = "offline_access Calendars.ReadWrite";
    private HttpClient Client() => httpFactory.CreateClient("microsoft");

    public string BuildAuthorizeUrl(string state, string redirectUri)
        => $"{Authority}/authorize?client_id={Uri.EscapeDataString(ClientId)}&response_type=code"
           + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&scope={Uri.EscapeDataString(Scope)}&state={Uri.EscapeDataString(state)}";

    private async Task<(string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt)> TokenPostAsync(
        Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Client().PostAsync($"{Authority}/token", new FormUrlEncodedContent(form), ct);
        var json = await ExternalJson.Read(response, ct, "Microsoft token");
        var access = ExternalJson.GetString(json, "access_token")
            ?? throw new HttpRequestException("Microsoft token response had no access_token");
        DateTimeOffset? expires = json.TryGetProperty("expires_in", out var exp) && exp.TryGetInt32(out var seconds)
            ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null;
        return (access, ExternalJson.GetString(json, "refresh_token"), expires);
    }

    public async Task<ExternalConnectResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
    {
        var tokens = await TokenPostAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code,
            ["client_id"] = ClientId, ["client_secret"] = ClientSecret,
            ["redirect_uri"] = redirectUri, ["scope"] = Scope,
        }, ct);

        using var meReq = Authed(HttpMethod.Get, $"{ApiBase}/me", tokens.AccessToken);
        using var meResp = await Client().SendAsync(meReq, ct);
        var me = await ExternalJson.Read(meResp, ct, "Microsoft /me");
        var email = ExternalJson.GetString(me, "mail", "userPrincipalName");

        using var calReq = Authed(HttpMethod.Get, $"{ApiBase}/me/calendars?$top=50", tokens.AccessToken);
        using var calResp = await Client().SendAsync(calReq, ct);
        var calendars = await ExternalJson.Read(calResp, ct, "Microsoft calendars");
        JsonElement? chosen = null;
        if (calendars.TryGetProperty("value", out var values))
            foreach (var cal in values.EnumerateArray())
            {
                if (ExternalJson.GetBool(cal, "isDefaultCalendar")) { chosen = cal; break; }
                chosen ??= cal;
            }
        if (chosen is null) throw new HttpRequestException("Microsoft account has no calendars");

        return new ExternalConnectResult(
            email,
            ExternalJson.GetString(chosen.Value, "id") ?? throw new HttpRequestException("Microsoft calendar had no id"),
            ExternalJson.GetString(chosen.Value, "name"),
            tokens.AccessToken, tokens.RefreshToken, tokens.ExpiresAt);
    }

    public async Task<(string, string?, DateTimeOffset?)> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var tokens = await TokenPostAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId, ["client_secret"] = ClientSecret, ["scope"] = Scope,
        }, ct);
        return (tokens.AccessToken, tokens.RefreshToken, tokens.ExpiresAt);
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string accessToken)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Add("Prefer", "outlook.timezone=\"UTC\"");
        return req;
    }

    public async Task<(List<ExternalEvent>, string?)> ListEventsAsync(
        ExternalConnection conn, string accessToken, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var events = new List<ExternalEvent>();
        string? url = $"{ApiBase}/me/calendars/{Uri.EscapeDataString(conn.CalendarId ?? string.Empty)}/events?$top=200&$orderby=start/dateTime";
        var pages = 0;
        while (url is not null && pages++ < 10)
        {
            using var req = Authed(HttpMethod.Get, url, accessToken);
            using var response = await Client().SendAsync(req, ct);
            var json = await ExternalJson.Read(response, ct, "Microsoft events");
            if (json.TryGetProperty("value", out var values))
                foreach (var item in values.EnumerateArray())
                {
                    var id = ExternalJson.GetString(item, "id");
                    if (id is null) continue;
                    var start = ExternalJson.ParseWhen(item.GetProperty("start"), "dateTime");
                    var end = ExternalJson.ParseWhen(item.GetProperty("end"), "dateTime");
                    var deleted = ExternalJson.GetBool(item, "isCancelled");
                    if (!deleted && (end <= from || start >= to)) continue;
                    events.Add(new ExternalEvent(
                        id,
                        ExternalJson.GetString(item, "subject") ?? "(no title)",
                        ExternalJson.GetString(item, "bodyPreview"),
                        item.TryGetProperty("location", out var loc) ? ExternalJson.GetString(loc, "displayName") : null,
                        start, end,
                        item.TryGetProperty("isAllDay", out var ad) && ad.ValueKind == JsonValueKind.True,
                        deleted));
                }
            url = ExternalJson.GetString(json, "@odata.nextLink");
        }
        return (events, null);
    }

    private static object WriteBody(ExternalWritePayload p) => new
    {
        subject = p.Title,
        body = new { contentType = "text", content = p.Description ?? string.Empty },
        location = new { displayName = p.Location ?? string.Empty },
        start = new { dateTime = p.Start.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss"), timeZone = "UTC" },
        end = new { dateTime = p.End.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss"), timeZone = "UTC" },
        isAllDay = p.IsAllDay,
    };

    private string EventsUrl(ExternalConnection conn, string? externalId = null)
        => $"{ApiBase}/me/calendars/{Uri.EscapeDataString(conn.CalendarId ?? string.Empty)}/events"
           + (externalId is null ? string.Empty : $"/{Uri.EscapeDataString(externalId)}");

    public async Task<string> CreateEventAsync(ExternalConnection conn, string accessToken, ExternalWritePayload payload, CancellationToken ct)
    {
        using var req = Authed(HttpMethod.Post, EventsUrl(conn), accessToken);
        req.Content = JsonContent.Create(WriteBody(payload));
        using var response = await Client().SendAsync(req, ct);
        var json = await ExternalJson.Read(response, ct, "Microsoft create event");
        return ExternalJson.GetString(json, "id") ?? throw new HttpRequestException("Microsoft create returned no id");
    }

    public async Task UpdateEventAsync(ExternalConnection conn, string accessToken, string externalId, ExternalWritePayload payload, CancellationToken ct)
    {
        using var req = Authed(new HttpMethod("PATCH"), EventsUrl(conn, externalId), accessToken);
        req.Content = JsonContent.Create(WriteBody(payload));
        using var response = await Client().SendAsync(req, ct);
        await ExternalJson.Read(response, ct, "Microsoft update event");
    }

    public async Task DeleteEventAsync(ExternalConnection conn, string accessToken, string externalId, CancellationToken ct)
    {
        using var req = Authed(HttpMethod.Delete, EventsUrl(conn, externalId), accessToken);
        using var response = await Client().SendAsync(req, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
            throw new HttpRequestException($"Microsoft delete failed: {(int)response.StatusCode}");
    }
}
