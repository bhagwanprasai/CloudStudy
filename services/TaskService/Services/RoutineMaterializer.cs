using Microsoft.Extensions.DependencyInjection;

namespace TaskService.Services;

/// <summary>
/// Background pass that materializes today's routine instances for every user once a
/// minute. The same guarantee also runs lazily on task queries, so a stopped service
/// still catches up the next time the user opens Tasks; materialization is idempotent.
/// </summary>
public class RoutineMaterializer(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<RoutineMaterializer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var tasks = scope.ServiceProvider.GetRequiredService<TaskItemService>();
                await tasks.EnsureRoutinesForAllUsersAsync();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Routine materialization failed; will retry");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken);
        }
    }
}
