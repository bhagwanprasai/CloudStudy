using AuthService.Data;
using AuthService.Models;
using AuthService.Services;
using BuildingBlocks.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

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

// Single-deployment mode: no login screen. The local user is seeded once with a
// random (never exposed) password; the SPA trades it for tokens via
// POST /api/auth/single-user-session. Only when SingleUser__Enabled=true.
if (builder.Configuration.GetValue<bool>("SingleUser:Enabled"))
{
    using var scope = app.Services.CreateScope();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    var email = builder.Configuration["SingleUser:Email"] ?? "local@productivity.local";
    if (await users.FindByEmailAsync(email) is null)
    {
        var localUser = new AppUser
        {
            UserName = email,
            Email = email,
            DisplayName = builder.Configuration["SingleUser:DisplayName"] ?? "Local User"
        };
        var created = await users.CreateAsync(localUser, "Aa1!" + Guid.NewGuid().ToString("N"));
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        if (created.Succeeded)
            logger.LogInformation("Single-user account seeded: {Email}", email);
        else
            logger.LogWarning("Failed to seed single-user account: {Errors}",
                string.Join(", ", created.Errors.Select(e => e.Description)));
    }
}

app.Run();