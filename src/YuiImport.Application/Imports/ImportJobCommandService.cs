using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Exceptions;

namespace YuiImport.Application.Imports;

public enum RetryCommandResult
{
    Queued = 0,
    AlreadyQueued = 1,
    Rejected = 2,
    NotFound = 3
}

public sealed class ImportJobCommandService
{
    private readonly IImportJobRepository _jobs;
    private readonly ImportOptions _options;

    public ImportJobCommandService(IImportJobRepository jobs, IOptions<ImportOptions> options)
    {
        _jobs = jobs;
        _options = options.Value;
    }

    public async Task<RetryCommandResult> RetryAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var queued = await _jobs.TryQueueRetryAsync(jobId, _options.MaxJobAttempts, manual: true, DateTimeOffset.UtcNow, cancellationToken);
        if (queued)
            return RetryCommandResult.Queued;

        var job = await _jobs.FindAsync(jobId, cancellationToken);
        if (job is null)
            return RetryCommandResult.NotFound;
        var eligibility = job.EvaluateRetry(_options.MaxJobAttempts);
        return eligibility == Domain.Enums.RetryEligibility.AlreadyQueued
            ? RetryCommandResult.AlreadyQueued
            : RetryCommandResult.Rejected;
    }

    public async Task<ImportJobDto?> CancelAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await _jobs.FindAsync(jobId, cancellationToken);
        if (job is null)
            return null;
        job.RequestCancel();
        await _jobs.SaveChangesAsync(cancellationToken);
        return ImportJobMapper.ToDto(job);
    }
}
