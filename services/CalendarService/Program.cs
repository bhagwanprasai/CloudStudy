using BuildingBlocks.Hosting;
using CalendarService.Data;
using CalendarService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<CalendarDbContext>();

builder.Services.AddScoped<EventService>();
builder.Services.AddScoped<TaskEventHandler>();
builder.Services.AddScoped<CalendarEventHandler>();
builder.Services.AddScoped<TokenProtector>();
builder.Services.AddScoped<ExternalSyncService>();
builder.Services.AddSingleton<GoogleCalendarClient>();
builder.Services.AddSingleton<MicrosoftGraphClient>();
builder.Services.AddSingleton<CalDavClient>();
builder.Services.AddHttpClient("google", c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient("microsoft", c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient("caldav", c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHostedService<ExternalCalendarSyncService>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<CalendarDbContext>();

app.Run();
