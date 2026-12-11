using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskService.Data;

namespace TaskService.Services;

/// <summary>
/// Polls the OutboxMessages table and publishes unprocessed events to the task-events SNS topic.
/// Delivery is at-least-once: a crash between publish and save re-sends the event, so consumers must be idempotent.
/// Runs as a single instance; scaling out would need row locking (FOR UPDATE SKIP LOCKED).
/// </summary>
public class OutboxPublisher : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private readonly IServiceScopeFactory _scopes;
    private readonly IAmazonSimpleNotificationService _sns;
    private readonly MessagingOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<OutboxPublisher> _logger;

    private string? _topicArn;
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    public OutboxPublisher(
        IServiceScopeFactory scopes,
        IAmazonSimpleNotificationService sns,
        IOptions<MessagingOptions> options,
        TimeProvider time,
        ILogger<OutboxPublisher> logger)
    {
        _scopes = scopes;
        _sns = sns;
        _options = options.Value;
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
                _topicArn = null;
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxBackoff.Ticks));
                _logger.LogWarning(ex, "Outbox publishing failed, retrying in {Delay}", delay);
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

        // CreateTopic is idempotent and returns the existing ARN
        _topicArn ??= (await _sns.CreateTopicAsync(_options.TaskEventsTopic, ct)).TopicArn;

        var published = 0;
        foreach (var message in messages)
        {
            try
            {
                await _sns.PublishAsync(new PublishRequest
                {
                    TopicArn = _topicArn,
                    Message = message.Payload,
                    MessageAttributes = new Dictionary<string, MessageAttributeValue>
                    {
                        [MessageAttributes.EventType] = new() { DataType = "String", StringValue = message.Type },
                        [MessageAttributes.EventId] = new() { DataType = "String", StringValue = message.Id.ToString() }
                    }
                }, ct);

                message.ProcessedAt = _time.GetUtcNow();
                message.LastError = null;
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                await db.SaveChangesAsync(ct);
                // Stop here so later events for the same task aren't published before this one
                throw;
            }
        }

        await db.SaveChangesAsync(ct);
        _logger.LogDebug("Published {Count} task events", published);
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
