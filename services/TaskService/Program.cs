using BuildingBlocks.Hosting;
using BuildingBlocks.Messaging;
using TaskService.Data;
using TaskService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<TaskDbContext>();

builder.Services.AddScoped<TaskItemService>();

// Task events -> SNS (Floci locally) -> CalendarService
if (builder.Configuration.GetValue("Messaging:Enabled", true))
{
    builder.Services.AddAwsMessaging(builder.Configuration);
    builder.Services.AddHostedService<OutboxPublisher>();
}

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<TaskDbContext>();

app.Run();