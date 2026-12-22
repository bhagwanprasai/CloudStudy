using Microsoft.Extensions.DependencyInjection;

namespace CalendarService.Services;

/// <summary>Periodic pull-sync for every connected external calendar (every 15 minutes).</summary>
public class ExternalCalendarSyncService(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<ExternalCalendarSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sync = scope.ServiceProvider.GetRequiredService<ExternalSyncService>();
                await sync.SyncAllConnectionsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "External calendar sync pass failed; will retry");
            }

            await Task.Delay(TimeSpan.FromMinutes(15), time, stoppingToken);
        }
    }
}
