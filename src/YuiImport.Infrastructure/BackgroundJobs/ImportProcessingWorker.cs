using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;

namespace YuiImport.Infrastructure.BackgroundJobs;

public sealed class ImportProcessingWorker : BackgroundService
{
    private readonly IOptions<ImportOptions> _options;
    private readonly ILogger<ImportProcessingWorker> _logger;

    public ImportProcessingWorker(IOptions<ImportOptions> options, ILogger<ImportProcessingWorker> logger)
    {
        _options = options;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Value.WorkerEnabled)
        {
            _logger.LogInformation(
                "Import worker is disabled. SKIP LOCKED claim, lease renewal, CSV streaming, and batch resume are not running.");
            return Task.CompletedTask;
        }

        _logger.LogError(
            "Import:WorkerEnabled is true, but the worker loop is not implemented. No job will be claimed.");
        return Task.CompletedTask;
    }
}
