using Microsoft.EntityFrameworkCore;
using PomodoroService.Data;
using PomodoroService.Models;

namespace PomodoroService.Services;

/// <summary>
/// Completes running sessions whose time is up, so the timer finishes even with every client closed,
/// and starts the next session when the user has auto-start enabled.
/// </summary>
public class SessionCompleter : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<SessionCompleter> _logger;

    public SessionCompleter(IServiceScopeFactory scopes, TimeProvider time, ILogger<SessionCompleter> logger)
    {
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, _time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CompleteDueSessionsAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Auto-completing sessions failed");
            }
        }
    }

    private async Task CompleteDueSessionsAsync()
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PomodoroDbContext>();
        var timerService = scope.ServiceProvider.GetRequiredService<TimerService>();

        var now = _time.GetUtcNow();
        var running = await db.Sessions.Where(s => s.Status == SessionStatus.Running).ToListAsync();

        foreach (var session in running.Where(s => s.RemainingSeconds(now) == 0))
        {
            var (_, next) = await timerService.AutoCompleteAsync(session);
            _logger.LogInformation("Auto-completed {Type} session {Id}; next started: {Next}",
                session.Type, session.Id, next?.Type.ToString() ?? "no");
        }
    }
}
