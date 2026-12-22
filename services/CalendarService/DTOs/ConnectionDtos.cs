using System.ComponentModel.DataAnnotations;

namespace CalendarService.DTOs;

public record ConnectionStatusDto(
    string Provider,
    bool Configured,
    bool Connected,
    string? AccountEmail,
    string? CalendarName,
    string? ServerUrl,
    DateTimeOffset? LastSyncedAt,
    string? LastSyncError);

public record StartOAuthResponseDto(string Url);

public record CalDavConnectDto(
    [Required, Url] string ServerUrl,
    [Required, StringLength(300, MinimumLength = 1)] string Username,
    [Required, StringLength(500, MinimumLength = 1)] string Password);

public record FeedTokenDto(string Token, string Url);

public record ImportIcsDto([Required] string Ics);

public record ImportResultDto(int Imported, int Skipped);
