using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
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
        var leaseSeconds = Math.Max(
            Math.Max(1, _options.LeaseSeconds),
            Math.Max(1, _options.HeartbeatSeconds) + 1);
        return await jobs.TryClaimNextAsync(
            _workerId,
            now,
            now.AddSeconds(leaseSeconds),
            Math.Max(1, _options.MaxJobAttempts),
            cancellationToken);
    }

    private async Task ProcessJobAsync(
        YuiImport.Domain.Entities.ImportJob job,
        CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var processor = services.GetRequiredService<ImportJobProcessor>();
        var jobs = services.GetRequiredService<IImportJobRepository>();

        using var processingCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeatTask = MaintainLeaseAsync(job, processingCts, heartbeatCts.Token);

        try
        {
            _logger.LogInformation("Processing import job {JobId}, attempt {Attempt}.",
                job.Id, job.AttemptCount);

            await processor.ProcessAsync(job, _workerId, processingCts.Token);
            _logger.LogInformation("Finished import job {JobId}.", job.Id);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("Import job {JobId} stopped because the host is shutting down.", job.Id);
            throw;
        }
        catch (OperationCanceledException) when (processingCts.IsCancellationRequested)
        {
            // The heartbeat could not prove that this worker still owns the lease.
            // Stop processing and let the current lease expire or be reclaimed.
            _logger.LogWarning("Import job {JobId} stopped after lease ownership was lost.", job.Id);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Import job {JobId} failed.", job.Id);
            try
            {
                var (failureCode, isTransient) = ClassifyFailure(exception);
                var canRetry = isTransient && job.AttemptCount < Math.Max(1, _options.MaxJobAttempts);
                var retryDelaySeconds = Math.Min(
                    3600d,
                    Math.Max(1, _options.RetryCooldownSeconds) *
                    Math.Pow(2, Math.Max(0, job.AttemptCount - 1)));
                var retryAt = canRetry
                    ? DateTimeOffset.UtcNow.AddSeconds(retryDelaySeconds)
                    : (DateTimeOffset?)null;

                var persisted = await jobs.FailAsync(
                    job.Id,
                    _workerId,
                    job.FencingToken,
                    failureCode,
                    exception.Message,
                    DateTimeOffset.UtcNow,
                    CancellationToken.None,
                    canRetry,
                    retryAt);

                if (!persisted)
                    _logger.LogWarning("Failure state for import job {JobId} was not changed because its lease is no longer owned by this worker.", job.Id);
                else if (canRetry)
                    _logger.LogWarning("Import job {JobId} will be eligible for retry at {RetryAt}.", job.Id, retryAt);
            }
            catch (Exception persistenceException)
            {
                _logger.LogError(persistenceException,
                    "Could not persist failure state for import job {JobId}.", job.Id);
            }
        }
        finally
        {
            heartbeatCts.Cancel();
            try
            {
                await heartbeatTask;
            }
            catch (OperationCanceledException) when (heartbeatCts.IsCancellationRequested)
            {
                // Expected when processing finishes or the host is stopping.
            }
        }
    }

    private async Task MaintainLeaseAsync(
        YuiImport.Domain.Entities.ImportJob job,
        CancellationTokenSource processingCts,
        CancellationToken cancellationToken)
    {
        var heartbeatSeconds = Math.Max(1, _options.HeartbeatSeconds);
        var leaseSeconds = Math.Max(heartbeatSeconds + 1, _options.LeaseSeconds);

        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(heartbeatSeconds), cancellationToken);

                await using var heartbeatScope = _scopeFactory.CreateAsyncScope();
                var jobs = heartbeatScope.ServiceProvider.GetRequiredService<IImportJobRepository>();
                var renewed = await jobs.RenewLeaseAsync(
                    job.Id,
                    _workerId,
                    job.FencingToken,
                    DateTimeOffset.UtcNow.AddSeconds(leaseSeconds),
                    cancellationToken);

                if (renewed)
                    continue;

                _logger.LogWarning("Lease renewal failed for import job {JobId}; stopping this worker's processing.", job.Id);
                processingCts.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown after processing completes.
        }
        catch (Exception exception)
        {
            // Failing closed is safer than continuing work without a confirmed lease.
            _logger.LogError(exception, "Heartbeat failed for import job {JobId}; processing will be cancelled.", job.Id);
            processingCts.Cancel();
        }
    }

    private static (string FailureCode, bool IsTransient) ClassifyFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is FileNotFoundException or DirectoryNotFoundException)
                return ("IMPORT_FILE_NOT_FOUND", false);

            if (current is PostgresException postgres)
            {
                var state = postgres.SqlState;
                var transient = state.StartsWith("08", StringComparison.Ordinal) ||
                    state.StartsWith("53", StringComparison.Ordinal) ||
                    state.StartsWith("57", StringComparison.Ordinal) ||
                    state is "40001" or "40P01" or "55P03";
                return transient
                    ? (YuiImport.Domain.Entities.ImportJob.TransientDatabase, true)
                    : ("IMPORT_DATABASE_FAILED", false);
            }

            if (current is NpgsqlException)
                return (YuiImport.Domain.Entities.ImportJob.TransientDatabase, true);

            if (current is IOException)
                return (YuiImport.Domain.Entities.ImportJob.TransientIo, true);

            if (current is TimeoutException)
                return (YuiImport.Domain.Entities.ImportJob.TransientDatabase, true);
        }

        return ("IMPORT_PROCESSING_FAILED", false);
    }

}
