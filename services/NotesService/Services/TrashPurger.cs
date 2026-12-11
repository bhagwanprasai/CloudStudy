using Microsoft.EntityFrameworkCore;
using NotesService.Data;

namespace NotesService.Services;

/// <summary>Permanently deletes notes that have been in the trash longer than the retention period.</summary>
public class TrashPurger : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<TrashPurger> _logger;

    public TrashPurger(IServiceScopeFactory scopes, TimeProvider time, ILogger<TrashPurger> logger)
    {
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), _time);
        do
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<NotesDbContext>();
                var cutoff = _time.GetUtcNow() - NoteService.TrashRetention;
                var purged = await db.Notes.Where(n => n.DeletedAt < cutoff).ExecuteDeleteAsync(stoppingToken);
                if (purged > 0)
                    _logger.LogInformation("Purged {Count} notes from trash", purged);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Trash purge failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
