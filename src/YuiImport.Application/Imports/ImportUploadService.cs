using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Domain.Exceptions;
using YuiImport.Domain.Imports;

namespace YuiImport.Application.Imports;

public sealed class ImportUploadService
{
    private readonly IImportFileStore _files;
    private readonly IImportJobRepository _jobs;
    private readonly ImportOptions _options;

    public ImportUploadService(IImportFileStore files, IImportJobRepository jobs, IOptions<ImportOptions> options)
    {
        _files = files;
        _jobs = jobs;
        _options = options.Value;
    }

    public async Task<UploadAcceptedDto> UploadAsync(
        string? originalFileName,
        string? idempotencyKey,
        Stream content,
        CancellationToken cancellationToken,
        string? ownerId = null)
    {
        var safeName = SanitizeFileName(originalFileName);
        if (!safeName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new DomainException("Only .csv files can be imported.");

        var jobId = Guid.NewGuid();
        var hash = await _files.SaveAsync(jobId, content, _options.MaxUploadBytes, cancellationToken);
        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();

        if (key is not null)
        {
            var existing = await _jobs.FindByIdempotencyKeyAsync(key, cancellationToken);
            var decision = IdempotencyRules.Evaluate(existing?.ContentSha256, hash);
            if (decision == IdempotencyDecision.ReturnExisting)
            {
                _files.Delete(jobId);
                return new UploadAcceptedDto(existing!.Id, existing.Status, true);
            }

            if (decision == IdempotencyDecision.Conflict)
            {
                _files.Delete(jobId);
                throw new IdempotencyConflictException();
            }
        }

        var job = ImportJob.CreatePending(jobId, safeName, hash, key, _options.BatchSize, DateTimeOffset.UtcNow, ownerId);
        try
        {
            await _jobs.AddAsync(job, cancellationToken);
            return new UploadAcceptedDto(job.Id, job.Status, false);
        }
        catch (IdempotencyConflictException)
        {
            _files.Delete(jobId);
            if (key is null)
                throw;

            var existing = await _jobs.FindByIdempotencyKeyAsync(key, cancellationToken);
            if (existing is null)
                throw;
            var decision = IdempotencyRules.Evaluate(existing.ContentSha256, hash);
            if (decision == IdempotencyDecision.ReturnExisting)
                return new UploadAcceptedDto(existing.Id, existing.Status, true);
            throw;
        }
    }

    private static string SanitizeFileName(string? originalFileName)
    {
        var name = Path.GetFileName(originalFileName ?? "upload.csv");
        return string.IsNullOrWhiteSpace(name) ? "upload.csv" : name;
    }
}
