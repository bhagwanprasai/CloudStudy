using System.Text.Json;
using System.Threading.RateLimiting;
using BuildingBlocks.Auth;
using Microsoft.AspNetCore.RateLimiting;
using Scalar.AspNetCore;
using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);

const string correlationHeader = "X-Correlation-Id";

// Routes and downstream addresses live in appsettings.json under "ReverseProxy"
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

// Reject bad/expired tokens at the edge; services validate again (defence in depth)
builder.Services.AddJwtAuth(builder.Configuration);

builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    // SignalR needs credentials
    .AllowCredentials()
    .WithExposedHeaders(correlationHeader)));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Login/register brute-force protection, per client IP
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitPerMinute", 20),
            Window = TimeSpan.FromMinutes(1)
        }));

    // Everything else: per user when signed in, otherwise per IP
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true
                ? context.User.GetUserId()
                : context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:GlobalPermitPerMinute", 600),
                Window = TimeSpan.FromMinutes(1)
            }));
});

builder.Services.AddHttpClient("health", c => c.Timeout = TimeSpan.FromSeconds(3));

var app = builder.Build();

// Serve the built React SPA from wwwroot (present when built via the root Dockerfile).
// In local development without a frontend build, these no-op and / stays API-only.
var spaRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var spaIndex = Path.Combine(spaRoot, "index.html");
var serveSpa = File.Exists(spaIndex);
if (serveSpa)
{
    app.UseDefaultFiles(new DefaultFilesOptions { DefaultFileNames = ["index.html"] });
    app.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = ctx =>
        {
            // Vite fingerprints /assets/*, so they can be cached forever; HTML must always revalidate
            ctx.Context.Response.Headers.CacheControl =
                ctx.Context.Request.Path.StartsWithSegments("/assets")
                    ? "public, max-age=31536000, immutable"
                    : "no-cache";
        }
    });
}

// Baseline security headers for everything the gateway emits
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

// Tag every request so one call can be traced through each service's logs
app.Use(async (context, next) =>
{
    if (!context.Request.Headers.TryGetValue(correlationHeader, out var id) || string.IsNullOrWhiteSpace(id))
    {
        id = Guid.NewGuid().ToString("N");
        context.Request.Headers[correlationHeader] = id;
    }

    context.Response.Headers[correlationHeader] = id;
    await next();
});

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    // One Scalar page for every service; each document is proxied from /openapi/{service}.json
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("Productivity Suite API");
        options.AddPreferredSecuritySchemes("Bearer");
        options.AddDocument("auth", "Auth", "/openapi/auth.json", isDefault: true);
        options.AddDocument("tasks", "Tasks", "/openapi/tasks.json");
        options.AddDocument("calendar", "Calendar", "/openapi/calendar.json");
        options.AddDocument("notes", "Notes", "/openapi/notes.json");
        options.AddDocument("pomodoro", "Pomodoro", "/openapi/pomodoro.json");
        options.AddDocument("study", "Study", "/openapi/study.json");
        options.AddDocument("workout", "Workout", "/openapi/workout.json");
    });
}

// Aggregated health: the gateway is healthy only when every core downstream service is.
// Clusters listed in Health:OptionalClusters (profile-based modules) report "Disabled"
// instead of degrading the whole gateway when their profile is off.
var optionalClusters = new HashSet<string>(
    builder.Configuration.GetSection("Health:OptionalClusters").Get<string[]>() ?? [], StringComparer.OrdinalIgnoreCase);
app.MapGet("/health", async (IProxyConfigProvider proxyConfig, IHttpClientFactory httpFactory, CancellationToken ct) =>
{
    var client = httpFactory.CreateClient("health");
    var checks = proxyConfig.GetConfig().Clusters.Select(async cluster =>
    {
        var optional = optionalClusters.Contains(cluster.ClusterId);
        var address = cluster.Destinations!.Values.First().Address.TrimEnd('/');
        try
        {
            using var response = await client.GetAsync($"{address}/health", ct);
            var status = response.IsSuccessStatusCode ? "Healthy" : $"Unhealthy ({(int)response.StatusCode})";
            return (cluster.ClusterId, Status: optional && status != "Healthy" ? "Disabled" : status);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (cluster.ClusterId, Status: optional ? "Disabled" : "Unreachable");
        }
    });

    var results = await Task.WhenAll(checks);
    var healthy = results.All(r => r.Status is "Healthy" or "Disabled");
    return Results.Json(
        new
        {
            status = healthy ? "Healthy" : "Degraded", services = results.ToDictionary(r => r.ClusterId, r => r.Status)
        },
        new JsonSerializerOptions(JsonSerializerDefaults.Web),
        statusCode: healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous().DisableRateLimiting();

app.MapReverseProxy();

// Client-side routing: unknown non-API paths return the SPA shell; API-shaped paths 404
if (serveSpa)
{
    app.MapFallback(async context =>
    {
        var path = context.Request.Path.Value ?? "";
        var isBackendPath = path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/hubs", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/openapi", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/scalar", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/health", StringComparison.OrdinalIgnoreCase);
        if (isBackendPath)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { error = "Not found" });
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache";
        await context.Response.SendFileAsync(spaIndex);
    });
}

app.Run();