using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using TaskService.Data;

namespace TaskService.Services;

/// <summary>
/// Polls the OutboxMessages table and delivers each event to CalendarService over HTTP
/// (POST {CalendarBaseUrl}/internal/task-events, authenticated with a shared secret).
/// Delivery is at-least-once: a failed delivery keeps the message in the outbox for a retry,
/// and the receiver is idempotent, so duplicates are safe.
/// Runs as a single instance; scaling out would need row locking (FOR UPDATE SKIP LOCKED).
/// </summary>
public class OutboxPublisher : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _time;
    private readonly ILogger<OutboxPublisher> _logger;

    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    public OutboxPublisher(
        IServiceScopeFactory scopes,
        IHttpClientFactory httpClientFactory,
        TimeProvider time,
        ILogger<OutboxPublisher> logger)
    {
        _scopes = scopes;
        _httpClientFactory = httpClientFactory;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = PollInterval;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var published = await PublishBatchAsync(stoppingToken);
                await CleanupAsync(stoppingToken);
                delay = PollInterval;

                // A full batch means there's probably more waiting
                if (published == BatchSize) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxBackoff.Ticks));
                _logger.LogWarning(ex, "Outbox delivery failed, retrying in {Delay}", delay);
            }

            await Task.Delay(delay, _time, stoppingToken);
        }
    }

    private async Task<int> PublishBatchAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskDbContext>();

        var messages = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null)
            .OrderBy(m => m.OccurredAt)
            .Take(BatchSize)
            .ToListAsync(ct);
        if (messages.Count == 0) return 0;

        var client = _httpClientFactory.CreateClient("calendar-events");
        var published = 0;

        foreach (var message in messages)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<TaskEventPayload>(message.Payload, JsonSerializerOptions.Web)
                              ?? throw new InvalidOperationException("Empty task event payload");
                var envelope = new TaskEventEnvelope(message.Id, message.Type, payload);

                using var response = await client.PostAsJsonAsync("/internal/task-events", envelope, ct);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException(
                        $"CalendarService responded {(int)response.StatusCode} {response.ReasonPhrase}");

                message.ProcessedAt = _time.GetUtcNow();
                message.LastError = null;
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                await db.SaveChangesAsync(ct);
                // Stop here so later events for the same task aren't delivered before this one
                throw;
            }
        }

        await db.SaveChangesAsync(ct);
        _logger.LogDebug("Delivered {Count} task events to CalendarService", published);
        return published;
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (now - _lastCleanup < TimeSpan.FromHours(1)) return;
        _lastCleanup = now;

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskDbContext>();
        var cutoff = now - Retention;
        await db.OutboxMessages.Where(m => m.ProcessedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
