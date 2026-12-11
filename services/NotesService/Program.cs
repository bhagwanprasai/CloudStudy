using BuildingBlocks.Hosting;
using NotesService.Data;
using NotesService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<NotesDbContext>();

builder.Services.AddScoped<NoteService>();
builder.Services.AddHostedService<TrashPurger>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<NotesDbContext>();

app.Run();