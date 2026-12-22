using System.Net;
using System.Text;
using System.Xml.Linq;
using CalendarService.Models;

namespace CalendarService.Services;

/// <summary>
/// Minimal CalDAV client: REPORT calendar-query pulls, PUT creates/updates,
/// DELETE removes. The user supplies a calendar collection URL directly
/// (e.g. Radicale's /user/calendar/). `accessToken` here is the decrypted
/// CalDAV password. Full-collection pulls each sync (no sync-token deltas in v1).
/// </summary>
public class CalDavClient(IHttpClientFactory httpFactory) : IExternalCalendarClient
{
    public string Provider => "CalDAV";
    public bool Configured => true;

    private HttpClient Client() => httpFactory.CreateClient("caldav");
    private static readonly XNamespace Dav = "DAV:";
    private static readonly XNamespace CalDavNs = "urn:ietf:params:xml:ns:caldav";

    private static HttpRequestMessage Authed(HttpMethod method, string url, string username, string password)
    {
        var req = new HttpRequestMessage(method, url);
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", basic);
        return req;
    }

    // OAuth-style members are unused for CalDAV (basic credentials instead).
    public string BuildAuthorizeUrl(string state, string redirectUri) => string.Empty;
    public Task<ExternalConnectResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
        => throw new NotSupportedException("CalDAV uses username/password, not OAuth");
    public Task<(string, string?, DateTimeOffset?)> RefreshAsync(string refreshToken, CancellationToken ct)
        => throw new NotSupportedException("CalDAV has no token refresh");

    /// <summary>Validates credentials + URL with a REPORT; returns events found.</summary>
    public async Task ValidateAsync(string serverUrl, string username, string password, CancellationToken ct)
    {
        await ReportAsync(serverUrl, username, password, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), ct);
    }

    public async Task<(List<ExternalEvent>, string?)> ListEventsAsync(
        ExternalConnection conn, string accessToken, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var events = await ReportAsync(conn.ServerUrl ?? string.Empty, conn.Username ?? string.Empty, accessToken, from, to, ct);
        return (events, null);
    }

    private async Task<List<ExternalEvent>> ReportAsync(
        string url, string username, string password, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new HttpRequestException("CalDAV calendar URL is missing");
        var body = $"""
            <?xml version="1.0" encoding="utf-8" ?>
            <C:calendar-query xmlns:D="DAV:" xmlns:C="urn:ietf:params:xml:ns:caldav">
              <D:prop><D:gethref/><C:calendar-data/></D:prop>
              <C:filter>
                <C:comp-filter name="VCALENDAR">
                  <C:comp-filter name="VEVENT">
                    <C:time-range start="{from.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}" end="{to.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}"/>
                  </C:comp-filter>
                </C:comp-filter>
              </C:filter>
            </C:calendar-query>
            """;

        using var req = Authed(new HttpMethod("REPORT"), url, username, password);
        req.Headers.Add("Depth", "1");
        req.Content = new StringContent(body, Encoding.UTF8, "application/xml");
        using var response = await Client().SendAsync(req, ct);
        var xml = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"CalDAV REPORT failed: {(int)response.StatusCode} {response.ReasonPhrase}");

        var events = new List<ExternalEvent>();
        var doc = XDocument.Parse(xml);
        foreach (var responseEl in doc.Descendants(Dav + "response"))
        {
            var href = responseEl.Element(Dav + "href")?.Value.Trim();
            var data = responseEl.Descendants(CalDavNs + "calendar-data").FirstOrDefault()?.Value;
            if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(data)) continue;
            var parsed = IcsParser.Parse(data);
            foreach (var e in parsed)
                events.Add(new ExternalEvent(href, e.Title, e.Description, e.Location, e.Start, e.End, e.IsAllDay, false));
        }
        return events;
    }

    private static string EventUrl(string calendarUrl, string externalId)
    {
        var baseUrl = calendarUrl.EndsWith('/') ? calendarUrl : calendarUrl + "/";
        return externalId.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? externalId
            : baseUrl + externalId.TrimStart('/');
    }

    public async Task<string> CreateEventAsync(ExternalConnection conn, string accessToken, ExternalWritePayload payload, CancellationToken ct)
    {
        var fileName = $"{payload.Uid}.ics";
        var url = EventUrl(conn.ServerUrl ?? string.Empty, fileName);
        using var req = Authed(HttpMethod.Put, url, conn.Username ?? string.Empty, accessToken);
        req.Content = new StringContent(
            IcsParser.BuildEvent(new IcsEvent(payload.Uid, payload.Title, payload.Description, payload.Location,
                payload.Start, payload.End, payload.IsAllDay), DateTimeOffset.UtcNow),
            Encoding.UTF8, "text/calendar");
        using var response = await Client().SendAsync(req, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Created)
            throw new HttpRequestException($"CalDAV PUT failed: {(int)response.StatusCode}");
        return fileName;
    }

    public async Task UpdateEventAsync(ExternalConnection conn, string accessToken, string externalId, ExternalWritePayload payload, CancellationToken ct)
    {
        using var req = Authed(HttpMethod.Put, EventUrl(conn.ServerUrl ?? string.Empty, externalId), conn.Username ?? string.Empty, accessToken);
        req.Content = new StringContent(
            IcsParser.BuildEvent(new IcsEvent(payload.Uid, payload.Title, payload.Description, payload.Location,
                payload.Start, payload.End, payload.IsAllDay), DateTimeOffset.UtcNow),
            Encoding.UTF8, "text/calendar");
        using var response = await Client().SendAsync(req, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"CalDAV PUT (update) failed: {(int)response.StatusCode}");
    }

    public async Task DeleteEventAsync(ExternalConnection conn, string accessToken, string externalId, CancellationToken ct)
    {
        using var req = Authed(HttpMethod.Delete, EventUrl(conn.ServerUrl ?? string.Empty, externalId), conn.Username ?? string.Empty, accessToken);
        using var response = await Client().SendAsync(req, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
            throw new HttpRequestException($"CalDAV DELETE failed: {(int)response.StatusCode}");
    }
}
