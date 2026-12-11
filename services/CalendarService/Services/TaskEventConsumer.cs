using System.Text.Json;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using BuildingBlocks.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Options;

namespace CalendarService.Services;

public class CalendarMessagingOptions : MessagingOptions
{
    public string CalendarQueue { get; set; } = "calendar-task-events";
}

/// <summary>
/// Subscribes an SQS queue to the task-events SNS topic and feeds every message to <see cref="TaskEventHandler"/>.
/// Failed messages become visible again and are retried; after 5 attempts they go to a dead-letter queue.
/// </summary>
public class TaskEventConsumer : BackgroundService
{
    private const int MaxReceiveCount = 5;

    private readonly IServiceScopeFactory _scopes;
    private readonly IAmazonSQS _sqs;
    private readonly IAmazonSimpleNotificationService _sns;
    private readonly CalendarMessagingOptions _options;
    private readonly ILogger<TaskEventConsumer> _logger;

    public TaskEventConsumer(
        IServiceScopeFactory scopes,
        IAmazonSQS sqs,
        IAmazonSimpleNotificationService sns,
        IOptions<CalendarMessagingOptions> options,
        ILogger<TaskEventConsumer> logger)
    {
        _scopes = scopes;
        _sqs = sqs;
        _sns = sns;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? queueUrl = null;
        var delay = TimeSpan.FromSeconds(2);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                queueUrl ??= await EnsureSubscriptionAsync(stoppingToken);
                await PollAsync(queueUrl, stoppingToken);
                delay = TimeSpan.FromSeconds(2);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                queueUrl = null;
                _logger.LogWarning(ex, "Task event consumer error, retrying in {Delay}", delay);
                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
            }
        }
    }

    /// <summary>Creates topic, queue + DLQ and the subscription. Every call is idempotent.</summary>
    private async Task<string> EnsureSubscriptionAsync(CancellationToken ct)
    {
        var topicArn = (await _sns.CreateTopicAsync(_options.TaskEventsTopic, ct)).TopicArn;

        var dlqUrl = (await _sqs.CreateQueueAsync($"{_options.CalendarQueue}-dlq", ct)).QueueUrl;
        var dlqArn = await GetQueueArnAsync(dlqUrl, ct);

        var queueUrl = (await _sqs.CreateQueueAsync(_options.CalendarQueue, ct)).QueueUrl;
        var queueArn = await GetQueueArnAsync(queueUrl, ct);

        await _sqs.SetQueueAttributesAsync(queueUrl, new Dictionary<string, string>
        {
            ["RedrivePolicy"] = JsonSerializer.Serialize(new { deadLetterTargetArn = dlqArn, maxReceiveCount = MaxReceiveCount }),
            // Lets the topic deliver into the queue on real AWS (Floci doesn't enforce it)
            ["Policy"] = JsonSerializer.Serialize(new
            {
                Version = "2012-10-17",
                Statement = new[]
                {
                    new
                    {
                        Effect = "Allow",
                        Principal = new { Service = "sns.amazonaws.com" },
                        Action = "sqs:SendMessage",
                        Resource = queueArn,
                        Condition = new { ArnEquals = new Dictionary<string, string> { ["aws:SourceArn"] = topicArn } }
                    }
                }
            })
        }, ct);

        await _sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = queueArn,
            // Deliver the payload as-is instead of wrapped in an SNS envelope
            Attributes = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" }
        }, ct);

        _logger.LogInformation("Consuming task events from {Queue} (topic {Topic})", queueUrl, topicArn);
        return queueUrl;
    }

    private async Task<string> GetQueueArnAsync(string queueUrl, CancellationToken ct)
        => (await _sqs.GetQueueAttributesAsync(queueUrl, ["QueueArn"], ct)).QueueARN;

    private async Task PollAsync(string queueUrl, CancellationToken ct)
    {
        var response = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            MaxNumberOfMessages = 10,
            WaitTimeSeconds = 10,
            MessageAttributeNames = ["All"]
        }, ct);

        foreach (var message in response.Messages ?? [])
        {
            try
            {
                var (eventType, payload) = Parse(message);
                await using var scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<TaskEventHandler>().HandleAsync(eventType, payload, ct);
                await _sqs.DeleteMessageAsync(queueUrl, message.ReceiptHandle, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not deleted: becomes visible again after the visibility timeout, then goes to the DLQ
                _logger.LogError(ex, "Failed to handle message {MessageId}", message.MessageId);
            }
        }
    }

    private static (string EventType, TaskEventPayload Payload) Parse(Message message)
    {
        var body = message.Body;
        string? eventType = null;

        if (message.MessageAttributes?.TryGetValue(MessageAttributes.EventType, out var attr) == true)
            eventType = attr.StringValue;

        // Fallback if raw delivery is off: unwrap the SNS notification envelope
        using (var doc = JsonDocument.Parse(body))
        {
            if (doc.RootElement.TryGetProperty("Type", out var type) && type.GetString() == "Notification")
            {
                body = doc.RootElement.GetProperty("Message").GetString()!;
                if (eventType is null
                    && doc.RootElement.TryGetProperty("MessageAttributes", out var attrs)
                    && attrs.TryGetProperty(MessageAttributes.EventType, out var et))
                    eventType = et.GetProperty("Value").GetString();
            }
        }

        var payload = JsonSerializer.Deserialize<TaskEventPayload>(body, JsonSerializerOptions.Web)
                      ?? throw new InvalidOperationException("Empty task event payload");
        return (eventType ?? throw new InvalidOperationException("Missing eventType attribute"), payload);
    }
}
