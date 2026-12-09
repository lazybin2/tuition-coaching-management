using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Operations;

namespace TuitionCoaching.Infrastructure.Operations;

// Runs the cleanup once a day at the configured hour (Bangladesh time)
public class CleanupWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly CleanupSettings _settings;
    private readonly ILogger<CleanupWorker> _logger;

    public CleanupWorker(IServiceScopeFactory scopes, IOptions<CleanupSettings> settings, ILogger<CleanupWorker> logger)
    {
        _scopes = scopes;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Enabled)
        {
            _logger.LogWarning("Cleanup is disabled (Cleanup:Enabled = false).");
            return;
        }

        var runHour = Math.Clamp(_settings.RunHour, 0, 23);
        DateOnly? lastRun = null;

        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var bdNow = DateTime.UtcNow.AddHours(6);
            var today = DateOnly.FromDateTime(bdNow);

            if (bdNow.Hour == runHour && lastRun != today)
            {
                lastRun = today;

                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ICleanupService>().RunAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Cleanup failed");
                }
            }

            try { await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}