using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Messaging;

public class MessagingOptions
{
    public const string Section = "Messaging";

    public bool Enabled { get; set; } = true;

    // Floci (local AWS emulator) by default; leave empty to use real AWS endpoints
    public string? ServiceUrl { get; set; } = "http://localhost:4566";
    public string Region { get; set; } = "us-east-1";
    public string AccessKey { get; set; } = "test";
    public string SecretKey { get; set; } = "test";

    public string TaskEventsTopic { get; set; } = "task-events";
}

public static class MessageAttributes
{
    public const string EventType = "eventType";
    public const string EventId = "eventId";
}

public static class MessagingExtensions
{
    public static IServiceCollection AddAwsMessaging(this IServiceCollection services, IConfiguration config)
    {
        var options = config.GetSection(MessagingOptions.Section).Get<MessagingOptions>() ?? new MessagingOptions();
        services.Configure<MessagingOptions>(config.GetSection(MessagingOptions.Section));

        var credentials = new BasicAWSCredentials(options.AccessKey, options.SecretKey);

        services.AddSingleton<IAmazonSimpleNotificationService>(_ =>
        {
            var snsConfig = new AmazonSimpleNotificationServiceConfig { AuthenticationRegion = options.Region };
            if (!string.IsNullOrEmpty(options.ServiceUrl)) snsConfig.ServiceURL = options.ServiceUrl;
            else snsConfig.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(options.Region);
            return new AmazonSimpleNotificationServiceClient(credentials, snsConfig);
        });

        services.AddSingleton<IAmazonSQS>(_ =>
        {
            var sqsConfig = new AmazonSQSConfig { AuthenticationRegion = options.Region };
            if (!string.IsNullOrEmpty(options.ServiceUrl)) sqsConfig.ServiceURL = options.ServiceUrl;
            else sqsConfig.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(options.Region);
            return new AmazonSQSClient(credentials, sqsConfig);
        });

        return services;
    }
}
