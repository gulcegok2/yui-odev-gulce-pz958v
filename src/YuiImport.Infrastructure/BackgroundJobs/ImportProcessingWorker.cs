using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.Interfaces;

namespace YuiImport.Infrastructure.BackgroundJobs;

public sealed class ImportProcessingWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ImportOptions _options;
    private readonly ILogger<ImportProcessingWorker> _logger;
    private readonly string _workerId = $"{Environment.MachineName}:{Guid.NewGuid():N}";

    public ImportProcessingWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<ImportOptions> options,
        ILogger<ImportProcessingWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.WorkerEnabled)
        {
            _logger.LogInformation("Import worker is disabled. Set Import:WorkerEnabled=true to start processing.");
            return;
        }

        var activeJobs = new HashSet<Task>();
        var maxConcurrency = Math.Max(1, _options.MaxConcurrentJobs);

        _logger.LogInformation("Import worker {WorkerId} started with concurrency {Concurrency}.",
            _workerId, maxConcurrency);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                activeJobs.RemoveWhere(task => task.IsCompleted);

                if (activeJobs.Count < maxConcurrency)
                {
                    var job = await ClaimNextAsync(stoppingToken);
                    if (job is not null)
                    {
                        var task = ProcessJobAsync(job, stoppingToken);
                        activeJobs.Add(task);
                        continue;
                    }
                }

                if (activeJobs.Count > 0)
                {
                    var delay = Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    await Task.WhenAny(activeJobs.Append(delay));
                }
                else
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down.
        }

        try
        {
            await Task.WhenAll(activeJobs);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Active jobs are left leased; another worker can reclaim them after lease expiry.
        }

        _logger.LogInformation("Import worker {WorkerId} stopped.", _workerId);
    }

    private async Task<YuiImport.Domain.Entities.ImportJob?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
        var now = DateTimeOffset.UtcNow;
        return await jobs.TryClaimNextAsync(_workerId, now,
            now.AddSeconds(_options.LeaseSeconds), cancellationToken);
    }

    private async Task ProcessJobAsync(
        YuiImport.Domain.Entities.ImportJob job,
        CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var processor = services.GetRequiredService<ImportJobProcessor>();
        var jobs = services.GetRequiredService<IImportJobRepository>();

        try
        {
            _logger.LogInformation("Processing import job {JobId}, attempt {Attempt}.",
                job.Id, job.AttemptCount);
            await processor.ProcessAsync(job, _workerId, stoppingToken);
            _logger.LogInformation("Finished import job {JobId}.", job.Id);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("Import job {JobId} stopped because the host is shutting down.", job.Id);
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Import job {JobId} failed.", job.Id);
            try
            {
                await jobs.FailAsync(job.Id, _workerId, job.FencingToken,
                    "IMPORT_PROCESSING_FAILED", exception.Message,
                    DateTimeOffset.UtcNow, CancellationToken.None);
            }
            catch (Exception persistenceException)
            {
                _logger.LogError(persistenceException,
                    "Could not persist failure state for import job {JobId}.", job.Id);
            }
        }
    }
}
