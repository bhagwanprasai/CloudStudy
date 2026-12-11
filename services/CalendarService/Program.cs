using BuildingBlocks.Hosting;
using BuildingBlocks.Messaging;
using CalendarService.Data;
using CalendarService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<CalendarDbContext>();

builder.Services.AddScoped<EventService>();
builder.Services.AddScoped<TaskEventHandler>();

// TaskService -> SNS (Floci locally) -> SQS -> calendar entries for scheduled tasks
if (builder.Configuration.GetValue("Messaging:Enabled", true))
{
    builder.Services.AddAwsMessaging(builder.Configuration);
    builder.Services.Configure<CalendarMessagingOptions>(builder.Configuration.GetSection(MessagingOptions.Section));
    builder.Services.AddHostedService<TaskEventConsumer>();
}

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<CalendarDbContext>();

app.Run();