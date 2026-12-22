namespace CalendarService.Models;

/// <summary>
/// One connected external calendar per (user, provider). Tokens are stored
/// AES-GCM-encrypted (see TokenProtector); passwords for CalDAV likewise.
/// </summary>
public class ExternalConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;

    // Google | Microsoft | CalDAV
    public string Provider { get; set; } = string.Empty;

    public string? AccountEmail { get; set; }
    public string? CalendarId { get; set; }
    public string? CalendarName { get; set; }

    // OAuth tokens (encrypted; null for CalDAV)
    public string? AccessTokenCipher { get; set; }
    public string? RefreshTokenCipher { get; set; }
    public DateTimeOffset? AccessTokenExpiresAt { get; set; }
    public string? SyncToken { get; set; }

    // CalDAV basics (password encrypted)
    public string? ServerUrl { get; set; }
    public string? Username { get; set; }
    public string? PasswordCipher { get; set; }

    public DateTimeOffset? LastSyncedAt { get; set; }
    public string? LastSyncError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Hashed subscription token for the public ICS feed (/feed/{token}.ics).</summary>
public class FeedToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
