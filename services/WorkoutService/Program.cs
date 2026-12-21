using BuildingBlocks.Auth;
using BuildingBlocks.Hosting;
using BuildingBlocks.Messaging;
using WorkoutService.Data;
using WorkoutService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<WorkoutDbContext>();

builder.Services.AddScoped<WorkoutTrackerService>();

var internalToken = InternalTokenAuth.Require(builder.Configuration);
builder.Services.AddHttpClient("outbox-calendar", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Peers:Calendar:BaseUrl"] ?? "http://localhost:5003");
    client.DefaultRequestHeaders.Add(InternalEventHeaders.Token, internalToken);
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHostedService<OutboxPublisher<WorkoutDbContext>>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<WorkoutDbContext>();

app.Run();
