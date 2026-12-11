using QMS.Api.Services;

namespace QMS.Api.Background;

/// <summary>
/// Every 60 s, applies each branch's saved default counter schedule (staff + lanes + open) once per day,
/// as soon as the branch opens. See <see cref="CounterDefaultsService.RunAutoApplyAsync"/> for the guards.
/// </summary>
public sealed class CounterDefaultsHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<CounterDefaultsHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(12), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<CounterDefaultsService>();
                await service.RunAutoApplyAsync(logger, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Default counter schedule auto-apply failed");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
