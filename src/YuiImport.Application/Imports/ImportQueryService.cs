using YuiImport.Application.Common;
using YuiImport.Application.DTOs;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Enums;

namespace YuiImport.Application.Imports;

public sealed class ImportQueryService
{
    private readonly IImportJobRepository _jobs;
    private readonly IImportErrorRepository _errors;

    public ImportQueryService(IImportJobRepository jobs, IImportErrorRepository errors)
    {
        _jobs = jobs;
        _errors = errors;
    }

    public async Task<(IReadOnlyList<ImportJobDto> Items, int Total)> ListAsync(
        ImportJobStatus? status,
        PageRequest page,
        CancellationToken cancellationToken,
        string? ownerId = null)
    {
        var result = await _jobs.ListAsync(status, page.Skip, page.NormalizedPageSize, cancellationToken, ownerId);
        return (result.Items.Select(ImportJobMapper.ToDto).ToArray(), result.Total);
    }

    public async Task<ImportJobDto?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var job = await _jobs.FindAsync(id, cancellationToken);
        return job is null ? null : ImportJobMapper.ToDto(job);
    }

    public async Task<bool> IsOwnedByAsync(Guid id, string ownerId, CancellationToken cancellationToken) =>
        await _jobs.FindOwnedAsync(id, ownerId, cancellationToken) is not null;

    public async Task<ImportProgressDto?> ProgressAsync(Guid id, CancellationToken cancellationToken)
    {
        var job = await _jobs.FindAsync(id, cancellationToken);
        return job is null ? null : ImportJobMapper.ToProgress(job);
    }

    public async Task<(IReadOnlyList<ImportErrorDto> Items, int Total)> ErrorsAsync(
        Guid id,
        PageRequest page,
        CancellationToken cancellationToken,
        string? errorCode = null,
        string? fieldName = null)
    {
        var result = await _errors.ListAsync(
            id, page.Skip, page.NormalizedPageSize, cancellationToken, errorCode, fieldName);
        return (result.Items.Select(ImportJobMapper.ToDto).ToArray(), result.Total);
    }

    public IAsyncEnumerable<YuiImport.Domain.Entities.ImportError> StreamErrorsAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? errorCode = null,
        string? fieldName = null) =>
        _errors.StreamAsync(
            id,
            cancellationToken,
            errorCode,
            fieldName);
}
