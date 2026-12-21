using BuildingBlocks.Auth;
using BuildingBlocks.Hosting;
using BuildingBlocks.Messaging;
using StudyService.Data;
using StudyService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<StudyDbContext>();

builder.Services.AddScoped<StudyTrackerService>();
builder.Services.AddScoped<TaskClient>();

// Internal calls (TaskService review tasks, CalendarService mirrors) share the secret.
var internalToken = InternalTokenAuth.Require(builder.Configuration);
builder.Services.AddHttpClient("tasks", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Peers:Tasks:BaseUrl"] ?? "http://localhost:5002");
    client.DefaultRequestHeaders.Add(InternalEventHeaders.Token, internalToken);
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient("outbox-calendar", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Peers:Calendar:BaseUrl"] ?? "http://localhost:5003");
    client.DefaultRequestHeaders.Add(InternalEventHeaders.Token, internalToken);
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHostedService<OutboxPublisher<StudyDbContext>>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<StudyDbContext>();

app.Run();
