using BuildingBlocks.Hosting;
using BuildingBlocks.Messaging;
using TaskService.Data;
using TaskService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<TaskDbContext>();

builder.Services.AddScoped<TaskItemService>();

// Task events -> CalendarService over HTTP (shared-secret authenticated).
// Delivery goes through the outbox table, so CalendarService can be down without losing events.
var calendarBaseUrl = builder.Configuration["Peers:Calendar:BaseUrl"] ?? "http://localhost:5003";
var internalToken = builder.Configuration["Internal:Token"]
    ?? throw new InvalidOperationException("Internal:Token is not configured. Set Internal__Token (see appsettings.json).");

builder.Services.AddHttpClient("calendar-events", client =>
{
    client.BaseAddress = new Uri(calendarBaseUrl);
    client.DefaultRequestHeaders.Add(InternalEventHeaders.Token, internalToken);
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddHostedService<RoutineMaterializer>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<TaskDbContext>();

app.Run();
