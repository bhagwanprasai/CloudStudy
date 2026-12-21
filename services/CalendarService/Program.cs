using BuildingBlocks.Hosting;
using CalendarService.Data;
using CalendarService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<CalendarDbContext>();

builder.Services.AddScoped<EventService>();
builder.Services.AddScoped<TaskEventHandler>();
builder.Services.AddScoped<CalendarEventHandler>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<CalendarDbContext>();

app.Run();
