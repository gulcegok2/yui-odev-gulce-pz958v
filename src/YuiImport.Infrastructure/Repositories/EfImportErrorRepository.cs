using Microsoft.EntityFrameworkCore;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.Repositories;

public sealed class EfImportErrorRepository : IImportErrorRepository
{
    private readonly ImportDbContext _db;

    public EfImportErrorRepository(ImportDbContext db)
    {
        _db = db;
    }

    public async Task<(IReadOnlyList<ImportError> Items, int Total)> ListAsync(
        Guid importJobId,
        int skip,
        int take,
        CancellationToken cancellationToken,
        string? errorCode = null,
        string? fieldName = null)
    {
        var query = BuildQuery(importJobId, errorCode, fieldName);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(error => error.RecordNumber)
            .ThenBy(error => error.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async IAsyncEnumerable<ImportError> StreamAsync(
        Guid importJobId,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken,
        string? errorCode = null,
        string? fieldName = null)
    {
        var query = BuildQuery(importJobId, errorCode, fieldName)
            .OrderBy(error => error.RecordNumber)
            .ThenBy(error => error.Id)
            .AsAsyncEnumerable();

        await foreach (var error in query.WithCancellation(cancellationToken))
            yield return error;
    }

    private IQueryable<ImportError> BuildQuery(Guid importJobId, string? errorCode, string? fieldName)
    {
        var query = _db.ImportErrors.AsNoTracking()
            .Where(error => error.ImportJobId == importJobId);

        if (!string.IsNullOrWhiteSpace(errorCode))
            query = query.Where(error => error.ErrorCode == errorCode.Trim());

        if (!string.IsNullOrWhiteSpace(fieldName))
            query = query.Where(error => error.FieldName == fieldName.Trim());

        return query;
    }
}
