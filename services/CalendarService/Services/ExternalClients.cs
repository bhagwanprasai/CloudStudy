using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CalendarService.Models;

namespace CalendarService.Services;

public record ExternalEvent(
    string ExternalId, string Title, string? Description, string? Location,
    DateTimeOffset Start, DateTimeOffset End, bool IsAllDay, bool Deleted);

public record ExternalConnectResult(
    string? AccountEmail, string CalendarId, string? CalendarName,
    string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt);

public record ExternalWritePayload(
    string Title, string? Description, string? Location,
    DateTimeOffset Start, DateTimeOffset End, bool IsAllDay, string Uid);

public interface IExternalCalendarClient
{
    string Provider { get; }
    bool Configured { get; }
    string BuildAuthorizeUrl(string state, string redirectUri);
    Task<ExternalConnectResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct);
    Task<(string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt)> RefreshAsync(string refreshToken, CancellationToken ct);
    Task<(List<ExternalEvent> Events, string? NextSyncToken)> ListEventsAsync(
        ExternalConnection conn, string accessToken, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
    Task<string> CreateEventAsync(ExternalConnection conn, string accessToken, ExternalWritePayload payload, CancellationToken ct);
    Task UpdateEventAsync(ExternalConnection conn, string accessToken, string externalId, ExternalWritePayload payload, CancellationToken ct);
    Task DeleteEventAsync(ExternalConnection conn, string accessToken, string externalId, CancellationToken ct);
}

/// <summary>
/// OAuth state: base64url(userId|provider|expiry) + HMAC-SHA256 with the deployment
/// JWT key. Prevents CSRF login confusion and binds the callback to a local user.
/// </summary>
public static class OAuthState
{
    public static string Create(string userId, string provider, IConfiguration config)
    {
        var payload = $"{userId}|{provider}|{DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds()}";
        var mac = Mac(payload, config);
        return Base64Url(Encoding.UTF8.GetBytes(payload)) + "." + Base64Url(mac);
    }

    public static string? Validate(string? state, string expectedProvider, IConfiguration config)
    {
        if (string.IsNullOrWhiteSpace(state)) return null;
        var parts = state.Split('.', 2);
        if (parts.Length != 2) return null;
        try
        {
            var payload = Encoding.UTF8.GetString(UnBase64Url(parts[0]));
            var expected = Base64Url(Mac(payload, config));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(parts[1])))
                return null;
            var fields = payload.Split('|');
            if (fields.Length != 3 || fields[1] != expectedProvider) return null;
            if (long.Parse(fields[2]) < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
            return fields[0];
        }
        catch (FormatException) { return null; }
    }

    private static byte[] Mac(string payload, IConfiguration config)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(config["Jwt:Key"] ?? "dev"));
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
    }

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] UnBase64Url(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }
}

internal static class ExternalJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static async Task<JsonElement> Read(HttpResponseMessage response, CancellationToken ct, string what)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{what} failed: {(int)response.StatusCode} {response.ReasonPhrase} {Truncate(body, 300)}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    public static string? GetString(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
            if (obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        return null;
    }

    public static bool GetBool(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    public static DateTimeOffset ParseWhen(JsonElement obj, string name)
    {
        var value = obj.TryGetProperty(name, out var v) ? v : default;
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()!;
            // Graph returns naive date-times with a separate timeZone field; treat as UTC (documented limitation).
            if (DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                    out var parsed))
                return parsed;
            if (DateOnly.TryParse(text, out var date))
                return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }
        if (value.ValueKind == JsonValueKind.Object)
        {
            var dateText = GetString(value, "date");
            if (dateText is not null && DateOnly.TryParse(dateText, out var d))
                return new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var dateTimeText = GetString(value, "dateTime");
            if (dateTimeText is not null && DateTimeOffset.TryParse(dateTimeText,
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                    out var parsed))
                return parsed;
        }
        return DateTimeOffset.UtcNow;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

// ───────────────────────── Google Calendar ─────────────────────────

public class GoogleCalendarClient(IHttpClientFactory httpFactory, IConfiguration config) : IExternalCalendarClient
{
    public string Provider => "Google";

    private string ClientId => config["Google:ClientId"] ?? string.Empty;
    private string ClientSecret => config["Google:ClientSecret"] ?? string.Empty;
    private string ApiBase => (config["Google:ApiBaseUrl"] ?? "https://www.googleapis.com/calendar/v3").TrimEnd('/');
    private string TokenUrl => config["Google:TokenUrl"] ?? "https://oauth2.googleapis.com/token";
    private string AuthorizeUrl => config["Google:AuthorizeUrl"] ?? "https://accounts.google.com/o/oauth2/v2/auth";
    private string UserInfoUrl => config["Google:UserInfoUrl"] ?? "https://openidconnect.googleapis.com/v1/userinfo";
    public bool Configured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    private HttpClient Client() => httpFactory.CreateClient("google");

    public string BuildAuthorizeUrl(string state, string redirectUri)
        => $"{AuthorizeUrl}?client_id={Uri.EscapeDataString(ClientId)}&response_type=code"
           + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&scope={Uri.EscapeDataString("https://www.googleapis.com/auth/calendar.events https://www.googleapis.com/auth/calendar.calendarlist.readonly")}"
           + $"&access_type=offline&prompt=consent&state={Uri.EscapeDataString(state)}";

    public async Task<ExternalConnectResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
    {
        var tokens = await TokenPostAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code,
            ["client_id"] = ClientId, ["client_secret"] = ClientSecret, ["redirect_uri"] = redirectUri,
        }, ct);
        var access = tokens.AccessToken;

        using var req = new HttpRequestMessage(HttpMethod.Get, UserInfoUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var userResp = await Client().SendAsync(req, ct);
        var email = userResp.IsSuccessStatusCode
            ? ExternalJson.GetString(await ExternalJson.Read(userResp, ct, "Google userinfo"), "email")
            : null;

        using var calReq = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/users/me/calendarList?maxResults=50");
        calReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var calResp = await Client().SendAsync(calReq, ct);
        var calendars = await ExternalJson.Read(calResp, ct, "Google calendarList");
        JsonElement? primary = null;
        if (calendars.TryGetProperty("items", out var items))
            foreach (var item in items.EnumerateArray())
            {
                if (ExternalJson.GetBool(item, "primary")) { primary = item; break; }
                primary ??= item;
            }
        if (primary is null)
            throw new HttpRequestException("Google account has no calendars");

        return new ExternalConnectResult(
            email,
            ExternalJson.GetString(primary.Value, "id") ?? "primary",
            ExternalJson.GetString(primary.Value, "summary"),
            access, tokens.RefreshToken, tokens.ExpiresAt);
    }

    public async Task<(string, string?, DateTimeOffset?)> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var tokens = await TokenPostAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId, ["client_secret"] = ClientSecret,
        }, ct);
        return (tokens.AccessToken, tokens.RefreshToken, tokens.ExpiresAt);
    }

    private async Task<(string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt)> TokenPostAsync(
        Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Client().PostAsync(TokenUrl, new FormUrlEncodedContent(form), ct);
        var json = await ExternalJson.Read(response, ct, "Google token");
        var access = ExternalJson.GetString(json, "access_token")
            ?? throw new HttpRequestException("Google token response had no access_token");
        DateTimeOffset? expires = json.TryGetProperty("expires_in", out var exp) && exp.TryGetInt32(out var seconds)
            ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null;
        return (access, ExternalJson.GetString(json, "refresh_token"), expires);
    }

    public async Task<(List<ExternalEvent>, string?)> ListEventsAsync(
        ExternalConnection conn, string accessToken, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var events = new List<ExternalEvent>();
        string? pageToken = null;
        string? syncToken = conn.SyncToken;
        string? nextSync = null;

        do
        {
            var query = new List<string> { "singleEvents=true", "showDeleted=true", "maxResults=2500" };
            if (pageToken is not null) query.Add($"pageToken={Uri.EscapeDataString(pageToken)}");
            else if (!string.IsNullOrWhiteSpace(syncToken)) query.Add($"syncToken={Uri.EscapeDataString(syncToken)}");
            else
            {
                query.Add($"timeMin={Uri.EscapeDataString(from.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"))}");
                query.Add($"timeMax={Uri.EscapeDataString(to.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"))}");
            }

            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"{ApiBase}/calendars/{Uri.EscapeDataString(conn.CalendarId ?? "primary")}/events?{string.Join("&", query)}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await Client().SendAsync(req, ct);
            var json = await ExternalJson.Read(response, ct, "Google events");

            if (json.TryGetProperty("items", out var items))
                foreach (var item in items.EnumerateArray())
                {
                    var id = ExternalJson.GetString(item, "id");
                    if (id is null) continue;
                    var deleted = ExternalJson.GetString(item, "status") == "cancelled";
                    events.Add(new ExternalEvent(
                        id,
                        ExternalJson.GetString(item, "summary") ?? "(no title)",
                        ExternalJson.GetString(item, "description"),
                        ExternalJson.GetString(item, "location"),
                        ExternalJson.ParseWhen(item.GetProperty("start"), "dateTime"),
                        ExternalJson.ParseWhen(item.GetProperty("end"), "dateTime"),
                        item.GetProperty("start").TryGetProperty("date", out _),
                        deleted));
                }

            pageToken = ExternalJson.GetString(json, "nextPageToken");
            nextSync = ExternalJson.GetString(json, "nextSyncToken") ?? nextSync;
        } while (pageToken is not null);

        return (events, nextSync ?? syncToken);
    }

    private static object WriteBody(ExternalWritePayload p)
    {
        var start = p.IsAllDay
            ? new Dictionary<string, string> { ["date"] = p.Start.UtcDateTime.ToString("yyyy-MM-dd") }
            : new Dictionary<string, string> { ["dateTime"] = p.Start.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") };
        var end = p.IsAllDay
            ? new Dictionary<string, string> { ["date"] = p.End.UtcDateTime.ToString("yyyy-MM-dd") }
            : new Dictionary<string, string> { ["dateTime"] = p.End.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ") };
        return new
        {
            summary = p.Title,
            description = p.Description,
            location = p.Location,
            start,
            end,
        };
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string accessToken)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return req;
    }

    public async Task<string> CreateEventAsync(ExternalConnection conn, string accessToken, ExternalWritePayload payload, CancellationToken ct)
    {
        using var req = Authed(HttpMethod.Post,
            $"{ApiBase}/calendars/{Uri.EscapeDataString(conn.CalendarId ?? "primary")}/events", accessToken);
        req.Content = JsonContent.Create(WriteBody(payload));
        using var response = await Client().SendAsync(req, ct);
        var json = await ExternalJson.Read(response, ct, "Google create event");
        return ExternalJson.GetString(json, "id") ?? throw new HttpRequestException("Google create returned no id");
    }

    public async Task UpdateEventAsync(ExternalConnection conn, string accessToken, string externalId, ExternalWritePayload payload, CancellationToken ct)
    {
        using var req = Authed(new HttpMethod("PATCH"),
            $"{ApiBase}/calendars/{Uri.EscapeDataString(conn.CalendarId ?? "primary")}/events/{Uri.EscapeDataString(externalId)}", accessToken);
        req.Content = JsonContent.Create(WriteBody(payload));
        using var response = await Client().SendAsync(req, ct);
        await ExternalJson.Read(response, ct, "Google update event");
    }

    public async Task DeleteEventAsync(ExternalConnection conn, string accessToken, string externalId, CancellationToken ct)
    {
        using var req = Authed(HttpMethod.Delete,
            $"{ApiBase}/calendars/{Uri.EscapeDataString(conn.CalendarId ?? "primary")}/events/{Uri.EscapeDataString(externalId)}", accessToken);
        using var response = await Client().SendAsync(req, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
            throw new HttpRequestException($"Google delete failed: {(int)response.StatusCode}");
    }
}
