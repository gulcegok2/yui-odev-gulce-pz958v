using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.Interfaces;

namespace YuiImport.Infrastructure.BackgroundJobs;

/// <summary>
/// Removes expired import files, abandoned partial uploads, and old files
/// that have no corresponding import job.
/// </summary>
public sealed class ImportFileCleanupService
{
    private readonly IImportJobRepository _jobs;
    private readonly IImportFileStore _files;
    private readonly ImportOptions _options;
    private readonly ILogger<ImportFileCleanupService> _logger;

    public ImportFileCleanupService(
        IImportJobRepository jobs,
        IImportFileStore files,
        IOptions<ImportOptions> options,
        ILogger<ImportFileCleanupService> logger)
    {
        _jobs = jobs;
        _files = files;
        _options = options.Value;
        _logger = logger;
    }

    public async Task CleanupOnceAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var batchSize = Math.Max(1, _options.FileCleanupBatchSize);
        var retentionCutoff = now.AddDays(-Math.Max(1, _options.FileRetentionDays));

        var expiredJobs = await _jobs.GetFileRetentionCandidatesAsync(
            retentionCutoff,
            batchSize,
            cancellationToken);

        foreach (var jobId in expiredJobs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // Delete first; if the database update fails, the next sweep is safe
                // because deleting an already missing file is a no-op.
                _files.Delete(jobId);
                var marked = await _jobs.MarkFileDeletedAsync(
                    jobId,
                    retentionCutoff,
                    now,
                    cancellationToken);

                if (!marked)
                    _logger.LogWarning(
                        "File for import job {JobId} was deleted, but its retention marker was not updated.",
                        jobId);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception,
                    "Could not delete expired file for import job {JobId}. It will be retried by a later cleanup sweep.",
                    jobId);
            }
        }

        var partialCutoff = now.AddHours(-Math.Max(1, _options.PartialFileMaxAgeHours));
        var stalePartialIds = _files.FindStalePartialFileIds(partialCutoff);

        foreach (var jobId in stalePartialIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _files.DeletePartial(jobId);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception,
                    "Could not delete abandoned partial upload {JobId}. It will be retried by a later cleanup sweep.",
                    jobId);
            }
        }

        var orphanCutoff = now.AddHours(-Math.Max(1, _options.OrphanFinalFileMaxAgeHours));
        var orphanBatch = new List<Guid>(batchSize);

        foreach (var jobId in _files.FindOldFinalFileIds(orphanCutoff))
        {
            cancellationToken.ThrowIfCancellationRequested();
            orphanBatch.Add(jobId);

            if (orphanBatch.Count < batchSize)
                continue;

            await DeleteOrphansAsync(orphanBatch, cancellationToken);
            orphanBatch.Clear();
        }

        if (orphanBatch.Count > 0)
            await DeleteOrphansAsync(orphanBatch, cancellationToken);
    }

    private async Task DeleteOrphansAsync(
        IReadOnlyCollection<Guid> candidateIds,
        CancellationToken cancellationToken)
    {
        var existingIds = await _jobs.FindExistingJobIdsAsync(candidateIds, cancellationToken);
        var existingSet = existingIds.ToHashSet();

        foreach (var jobId in candidateIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (existingSet.Contains(jobId))
                continue;

            try
            {
                _files.DeleteFinal(jobId);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception,
                    "Could not delete orphaned import file {JobId}. It will be retried by a later cleanup sweep.",
                    jobId);
            }
        }
    }
}
