using AuthService.Data;
using AuthService.Models;
using AuthService.Services;
using BuildingBlocks.Hosting;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPostgresDb<AppDbContext>();

// IdentityCore (not AddIdentity) so no cookie scheme is registered; this service is JWT-only
builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        // Upper + lower + digit, but no mandatory special character (NIST-friendly)
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<TokenService>();

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<AppDbContext>();

app.Run();