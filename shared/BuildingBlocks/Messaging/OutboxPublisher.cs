using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Messaging;

/// <summary>
/// Polls the service's OutboxMessages table and POSTs each event to the configured
/// receiver endpoint (default CalendarService's /internal/calendar-events) using the
/// "outbox-calendar" HttpClient (base address + internal token are registered by the
/// service's Program.cs — see TaskService for the pattern). At-least-once: failures
/// keep the row for retry and block later rows, so order is preserved per service.
/// </summary>
public class OutboxPublisher<TContext> : BackgroundService
    where TContext : DbContext, IOutboxDbContext
{
    private const int BatchSize = 50;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _time;
    private readonly ILogger<OutboxPublisher<TContext>> _logger;
    private readonly string _endpoint;
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    public OutboxPublisher(
        IServiceScopeFactory scopes,
        IHttpClientFactory httpClientFactory,
        TimeProvider time,
        IConfiguration configuration,
        ILogger<OutboxPublisher<TContext>> logger)
    {
        _scopes = scopes;
        _httpClientFactory = httpClientFactory;
        _time = time;
        _logger = logger;
        _endpoint = configuration["Outbox:Endpoint"] ?? "/internal/calendar-events";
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
                if (published == BatchSize) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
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
        var db = scope.ServiceProvider.GetRequiredService<TContext>();

        var messages = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null)
            .OrderBy(m => m.OccurredAt)
            .Take(BatchSize)
            .ToListAsync(ct);
        if (messages.Count == 0) return 0;

        var client = _httpClientFactory.CreateClient("outbox-calendar");
        var published = 0;

        foreach (var message in messages)
        {
            try
            {
                using var payload = JsonDocument.Parse(message.Payload);
                var envelope = new OutboxEnvelope(message.Id, message.Type, payload.RootElement.Clone());
                using var response = await client.PostAsJsonAsync(_endpoint, envelope, JsonOptions, ct);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException(
                        $"Receiver responded {(int)response.StatusCode} {response.ReasonPhrase}");

                message.ProcessedAt = _time.GetUtcNow();
                message.LastError = null;
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                await db.SaveChangesAsync(ct);
                throw;
            }
        }

        await db.SaveChangesAsync(ct);
        return published;
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        if (_time.GetUtcNow() - _lastCleanup < TimeSpan.FromHours(1)) return;
        _lastCleanup = _time.GetUtcNow();
        await db.OutboxMessages.Where(m => m.ProcessedAt < _time.GetUtcNow() - Retention)
            .ExecuteDeleteAsync(ct);
    }
}
