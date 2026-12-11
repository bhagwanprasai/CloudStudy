using System.Text.Json.Serialization;
using BuildingBlocks.Hosting;
using Microsoft.AspNetCore.SignalR;
using PomodoroService.Data;
using PomodoroService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<PomodoroDbContext>();

// String enums, same as the REST API
builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<IUserIdProvider, SubClaimUserIdProvider>();
builder.Services.AddSingleton<PomodoroNotifier>();
builder.Services.AddScoped<TimerService>();
builder.Services.AddScoped<StatsService>();
builder.Services.AddHostedService<SessionCompleter>();

var app = builder.Build();

app.UseServiceDefaults();
app.MapHub<PomodoroHub>("/hubs/pomodoro");
await app.MigrateDatabaseAsync<PomodoroDbContext>();

app.Run();