using System.Security.Cryptography;
using System.Text;
using CalendarService.Data;
using CalendarService.DTOs;
using CalendarService.Models;
using Microsoft.EntityFrameworkCore;

namespace CalendarService.Services;

/// <summary>
/// Owns external-calendar connections: OAuth token lifecycle (encrypted at rest),
/// pull-sync into CalendarEvent rows (Source=External), and best-effort push of
/// local manual events to the first connected provider. Push/pull failures never
/// fail the user's local write — they land in LastSyncError for the UI to show.
/// </summary>
public class ExternalSyncService(
    CalendarDbContext db,
    TokenProtector protector,
    GoogleCalendarClient google,
    MicrosoftGraphClient microsoft,
    CalDavClient calDav,
    IConfiguration config,
    TimeProvider time,
    ILogger<ExternalSyncService> logger)
{
    private DateTimeOffset Now => time.GetUtcNow();

    public IExternalCalendarClient ClientFor(string provider) => provider switch
    {
        "Google" => google,
        "Microsoft" => microsoft,
        "CalDAV" => calDav,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown provider"),
    };

    public string RedirectUriFor(string provider, string baseUrl)
        => config[$"{provider}:RedirectUri"] ?? $"{baseUrl}/api/calendar/connections/{provider.ToLowerInvariant()}/callback";

    public bool IsConfigured(string provider) => provider switch
    {
        "Google" => google.Configured,
        "Microsoft" => microsoft.Configured,
        "CalDAV" => true,
        _ => false,
    };

    public string StartOAuth(string userId, string provider, string baseUrl)
    {
        var client = ClientFor(provider);
        if (!client.Configured)
            throw new InvalidOperationException(
                $"{provider} is not configured. Set {provider.ToUpperInvariant()}_CLIENT_ID / {provider.ToUpperInvariant()}_CLIENT_SECRET (see .env.example).");
        var state = OAuthState.Create(userId, provider, config);
        return client.BuildAuthorizeUrl(state, RedirectUriFor(provider, baseUrl));
    }

    public async Task CompleteOAuthAsync(string userId, string provider, string code, string redirectUri, CancellationToken ct)
    {
        var client = ClientFor(provider);
        var result = await client.ExchangeCodeAsync(code, redirectUri, ct);
        var conn = await FindAsync(userId, provider) ?? NewConnection(userId, provider);
        conn.AccountEmail = result.AccountEmail;
        conn.CalendarId = result.CalendarId;
        conn.CalendarName = result.CalendarName;
        conn.AccessTokenCipher = protector.Protect(result.AccessToken);
        conn.RefreshTokenCipher = result.RefreshToken is null ? conn.RefreshTokenCipher : protector.Protect(result.RefreshToken);
        conn.AccessTokenExpiresAt = result.ExpiresAt;
        conn.SyncToken = null;
        await SaveConnAsync(conn);
        try { await SyncConnectionAsync(conn, ct); }
        catch (Exception ex) { logger.LogWarning(ex, "Initial {Provider} sync failed for {UserId}", provider, userId); }
    }

    public async Task ConnectCalDavAsync(string userId, string serverUrl, string username, string password, CancellationToken ct)
    {
        await calDav.ValidateAsync(serverUrl, username, password, ct);
        var conn = await FindAsync(userId, "CalDAV") ?? NewConnection(userId, "CalDAV");
        conn.ServerUrl = serverUrl.TrimEnd('/');
        conn.Username = username;
        conn.PasswordCipher = protector.Protect(password);
        conn.CalendarId = serverUrl.TrimEnd('/');
        conn.AccessTokenCipher = null;
        conn.RefreshTokenCipher = null;
        await SaveConnAsync(conn);
        try { await SyncConnectionAsync(conn, ct); }
        catch (Exception ex) { logger.LogWarning(ex, "Initial CalDAV sync failed for {UserId}", userId); }
    }

    public async Task<List<ConnectionStatusDto>> GetStatusesAsync(string userId)
    {
        var conns = await db.ExternalConnections.Where(c => c.UserId == userId).ToListAsync();
        var result = new List<ConnectionStatusDto>();
        foreach (var provider in new[] { "Google", "Microsoft", "CalDAV" })
        {
            var conn = conns.FirstOrDefault(c => c.Provider == provider);
            result.Add(new ConnectionStatusDto(
                Provider: provider,
                Configured: IsConfigured(provider),
                Connected: conn is not null,
                AccountEmail: conn?.AccountEmail ?? conn?.Username,
                CalendarName: conn?.CalendarName,
                ServerUrl: conn?.ServerUrl,
                LastSyncedAt: conn?.LastSyncedAt,
                LastSyncError: conn?.LastSyncError));
        }
        return result;
    }

    public async Task<List<ExternalConnection>> ListConnectionsAsync(string userId)
        => await db.ExternalConnections.Where(c => c.UserId == userId).ToListAsync();

    public async Task<bool> DisconnectAsync(string userId, string provider)
    {
        var conn = await FindAsync(userId, provider);
        if (conn is null) return false;
        db.ExternalConnections.Remove(conn);
        // Remove mirrors that came from this provider; detach pushed manual events.
        var mirrors = await db.Events.Where(e => e.UserId == userId && e.Source == EventSource.External && e.ExternalProvider == provider).ToListAsync();
        db.Events.RemoveRange(mirrors);
        var pushed = await db.Events.Where(e => e.UserId == userId && e.ExternalProvider == provider).ToListAsync();
        foreach (var ev in pushed)
        {
            ev.ExternalId = null;
            ev.ExternalProvider = null;
            ev.ExternalCalendarId = null;
        }
        await db.SaveChangesAsync();
        return true;
    }

    // ---------- Sync ----------

    public async Task SyncConnectionAsync(ExternalConnection conn, CancellationToken ct = default)
    {
        try
        {
            var token = await EnsureAccessTokenAsync(conn, ct);
            var client = ClientFor(conn.Provider);
            var (events, nextSync) = await client.ListEventsAsync(conn, token, Now.AddDays(-7), Now.AddDays(60), ct);
            if (nextSync is not null) conn.SyncToken = nextSync;

            foreach (var remote in events)
            {
                var existing = await db.Events.FirstOrDefaultAsync(e =>
                    e.UserId == conn.UserId && e.ExternalProvider == conn.Provider && e.ExternalId == remote.ExternalId, ct);

                if (remote.Deleted)
                {
                    if (existing is not null) existing.IsHidden = true;
                    continue;
                }

                var ev = existing ?? new CalendarEvent
                {
                    UserId = conn.UserId,
                    Source = EventSource.External,
                    SourceKind = conn.Provider,
                    SourceId = DeterministicGuid(conn.Provider, remote.ExternalId),
                    ExternalId = remote.ExternalId,
                    ExternalProvider = conn.Provider,
                    ExternalCalendarId = conn.CalendarId,
                    CreatedAt = Now,
                };
                if (existing is null) db.Events.Add(ev);

                ev.Title = Truncate(remote.Title, 200);
                ev.Description = Truncate(remote.Description, 4000);
                ev.Location = Truncate(remote.Location, 200);
                ev.Start = remote.Start.ToUniversalTime();
                ev.End = remote.End > remote.Start ? remote.End.ToUniversalTime() : remote.Start.AddMinutes(30).ToUniversalTime();
                if (remote.IsAllDay && ev.End < ev.Start.AddDays(1)) ev.End = ev.Start.AddDays(1);
                ev.IsAllDay = remote.IsAllDay;
                ev.IsHidden = false;
                ev.ExternalCalendarId = conn.CalendarId;
                ev.UpdatedAt = Now;
                ev.LastSourceEventAt = Now;
            }

            conn.LastSyncedAt = Now;
            conn.LastSyncError = null;
            conn.UpdatedAt = Now;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            conn.LastSyncError = Truncate(ex.Message, 500);
            conn.UpdatedAt = Now;
            try { await db.SaveChangesAsync(ct); } catch { /* surface original error below */ }
            throw;
        }
    }

    public async Task SyncAllConnectionsAsync(CancellationToken ct = default)
    {
        var conns = await db.ExternalConnections.ToListAsync(ct);
        foreach (var conn in conns)
        {
            try { await SyncConnectionAsync(conn, ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Scheduled sync failed for {Provider} user {UserId}", conn.Provider, conn.UserId); }
        }
    }

    /// <summary>Best-effort push of a local manual event to the first connected provider.</summary>
    public async Task PushUpsertAsync(CalendarEvent ev, CancellationToken ct = default)
    {
        if (ev.Source != EventSource.Manual || ev.Recurrence != RecurrenceFrequency.None) return;
        try
        {
            var conn = await db.ExternalConnections.Where(c => c.UserId == ev.UserId)
                .OrderBy(c => c.Provider == "Google" ? 0 : c.Provider == "Microsoft" ? 1 : 2)
                .FirstOrDefaultAsync(ct);
            if (conn is null) return;

            var token = await EnsureAccessTokenAsync(conn, ct);
            var client = ClientFor(conn.Provider);
            var payload = new ExternalWritePayload(
                ev.Title, ev.Description, ev.Location, ev.Start, ev.End, ev.IsAllDay,
                ev.ExternalId ?? $"{ev.Id}@productivity-suite");

            if (ev.ExternalId is not null && ev.ExternalProvider == conn.Provider)
            {
                await client.UpdateEventAsync(conn, token, ev.ExternalId, payload, ct);
            }
            else
            {
                var createdId = await client.CreateEventAsync(conn, token, payload, ct);
                // Defensive: never link two local rows to the same remote id
                // (provider id reuse would otherwise violate the unique index and
                // fail the user's save — push is best-effort by design).
                var collision = await db.Events.AnyAsync(e =>
                    e.Id != ev.Id && e.ExternalProvider == conn.Provider && e.ExternalId == createdId, ct);
                if (collision)
                {
                    logger.LogWarning("Provider {Provider} returned duplicate external id {ExternalId}; leaving event {EventId} unlinked",
                        conn.Provider, createdId, ev.Id);
                }
                else
                {
                    ev.ExternalId = createdId;
                    ev.ExternalProvider = conn.Provider;
                    ev.ExternalCalendarId = conn.CalendarId;
                    await db.SaveChangesAsync(ct);
                }
            }
            conn.LastSyncError = null;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Push is best-effort: it must never fail the local write that triggered it.
            logger.LogWarning(ex, "Push to external calendar failed for event {EventId}", ev.Id);
        }
    }

    public async Task PushDeleteAsync(CalendarEvent ev, CancellationToken ct = default)
    {
        if (ev.ExternalId is null || ev.ExternalProvider is null) return;
        try
        {
            var conn = await FindAsync(ev.UserId, ev.ExternalProvider);
            if (conn is null) return;
            var token = await EnsureAccessTokenAsync(conn, ct);
            await ClientFor(conn.Provider).DeleteEventAsync(conn, token, ev.ExternalId, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Remote delete failed for event {EventId}", ev.Id);
        }
    }

    // ---------- ICS feed + import ----------

    public async Task<string> CreateOrRotateFeedTokenAsync(string userId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var existing = await db.FeedTokens.FirstOrDefaultAsync(f => f.UserId == userId);
        var hash = HashToken(token);
        if (existing is null)
            db.FeedTokens.Add(new FeedToken { UserId = userId, TokenHash = hash });
        else
            existing.TokenHash = hash;
        await db.SaveChangesAsync();
        return token;
    }

    public async Task<bool> RevokeFeedTokenAsync(string userId)
    {
        var existing = await db.FeedTokens.FirstOrDefaultAsync(f => f.UserId == userId);
        if (existing is null) return false;
        db.FeedTokens.Remove(existing);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<string?> ResolveFeedUserAsync(string token)
    {
        var hash = HashToken(token);
        var feed = await db.FeedTokens.AsNoTracking().FirstOrDefaultAsync(f => f.TokenHash == hash);
        return feed?.UserId;
    }

    public async Task<(int Imported, int Skipped)> ImportIcsAsync(string userId, string ics)
    {
        var parsed = IcsParser.Parse(ics);
        var imported = 0;
        var skipped = 0;
        foreach (var item in parsed)
        {
            if (!string.IsNullOrWhiteSpace(item.Uid) &&
                await db.Events.AnyAsync(e => e.UserId == userId && e.ExternalId == item.Uid && e.ExternalProvider == "ICSImport"))
            {
                skipped++;
                continue;
            }
            db.Events.Add(new CalendarEvent
            {
                UserId = userId,
                Title = Truncate(item.Title, 200),
                Description = Truncate(item.Description, 4000),
                Location = Truncate(item.Location, 200),
                Start = item.Start.ToUniversalTime(),
                End = (item.End > item.Start ? item.End : item.Start.AddHours(1)).ToUniversalTime(),
                IsAllDay = item.IsAllDay,
                Source = EventSource.Manual,
                ExternalId = string.IsNullOrWhiteSpace(item.Uid) ? null : item.Uid,
                ExternalProvider = string.IsNullOrWhiteSpace(item.Uid) ? null : "ICSImport",
                CreatedAt = Now,
                UpdatedAt = Now,
            });
            imported++;
        }
        await db.SaveChangesAsync();
        return (imported, skipped);
    }

    // ---------- Internals ----------

    internal async Task<string> EnsureAccessTokenAsync(ExternalConnection conn, CancellationToken ct)
    {
        if (conn.Provider == "CalDAV")
            return protector.Unprotect(conn.PasswordCipher)
                ?? throw new InvalidOperationException("CalDAV password could not be decrypted (Jwt key changed?) — reconnect the calendar.");

        var access = protector.Unprotect(conn.AccessTokenCipher);
        if (access is not null && conn.AccessTokenExpiresAt is { } exp && exp > Now.AddMinutes(2))
            return access;

        var refresh = protector.Unprotect(conn.RefreshTokenCipher)
            ?? throw new InvalidOperationException("No refresh token stored — reconnect the calendar.");
        var (newAccess, newRefresh, expires) = await ClientFor(conn.Provider).RefreshAsync(refresh, ct);
        conn.AccessTokenCipher = protector.Protect(newAccess);
        if (newRefresh is not null) conn.RefreshTokenCipher = protector.Protect(newRefresh);
        conn.AccessTokenExpiresAt = expires;
        conn.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return newAccess;
    }

    private async Task<ExternalConnection?> FindAsync(string userId, string provider)
        => await db.ExternalConnections.FirstOrDefaultAsync(c => c.UserId == userId && c.Provider == provider);

    private static ExternalConnection NewConnection(string userId, string provider)
        => new() { UserId = userId, Provider = provider };

    private async Task SaveConnAsync(ExternalConnection conn)
    {
        if (conn.Id == Guid.Empty || !db.ExternalConnections.Local.Contains(conn) && db.Entry(conn).State == EntityState.Detached)
            db.ExternalConnections.Add(conn);
        conn.UpdatedAt = Now;
        await db.SaveChangesAsync();
    }

    private static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static Guid DeterministicGuid(string provider, string externalId)
        => new(MD5.HashData(Encoding.UTF8.GetBytes($"{provider}:{externalId}")));

    private static string Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Length <= max ? value : value[..max];
}
