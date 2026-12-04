using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;

namespace YuiImport.Infrastructure.BackgroundJobs;

/// <summary>Runs the import-file cleanup sweep on a low-frequency schedule.</summary>
public sealed class ImportFileCleanupWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ImportOptions _options;
    private readonly ILogger<ImportFileCleanupWorker> _logger;

    public ImportFileCleanupWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<ImportOptions> options,
        ILogger<ImportFileCleanupWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.WorkerEnabled)
        {
            _logger.LogInformation(
                "Import file cleanup is disabled because Import:WorkerEnabled is false.");
            return;
        }

        var interval = TimeSpan.FromMinutes(
            Math.Max(1, _options.FileCleanupIntervalMinutes));

        _logger.LogInformation(
            "Import file cleanup worker started. Sweep interval: {Interval}.",
            interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<ImportFileCleanupService>();
                await cleanup.CleanupOnceAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Import file cleanup sweep failed.");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("Import file cleanup worker stopped.");
    }
}
