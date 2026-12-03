using YuiImport.Domain.Entities;
using YuiImport.Domain.Enums;

namespace YuiImport.Application.Interfaces;

public interface IImportJobRepository
{
    Task AddAsync(ImportJob job, CancellationToken cancellationToken);
    Task<ImportJob?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<ImportJob?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);
    Task<(IReadOnlyList<ImportJob> Items, int Total)> ListAsync(
        ImportJobStatus? status,
        int skip,
        int take,
        CancellationToken cancellationToken);
    Task<bool> TryQueueRetryAsync(Guid id, int maxAttempts, bool manual, DateTimeOffset now, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
