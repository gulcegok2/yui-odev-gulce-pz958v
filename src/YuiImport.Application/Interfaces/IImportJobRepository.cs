using YuiImport.Domain.Entities;
using YuiImport.Domain.Enums;

namespace YuiImport.Application.Interfaces;

public interface IImportJobRepository
{
    Task AddAsync(ImportJob job, CancellationToken cancellationToken);
    Task<ImportJob?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<ImportJob?> FindOwnedAsync(Guid id, string ownerId, CancellationToken cancellationToken);
    Task<ImportJob?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);
    Task<(IReadOnlyList<ImportJob> Items, int Total)> ListAsync(
        ImportJobStatus? status,
        int skip,
        int take,
        CancellationToken cancellationToken,
        string? ownerId = null);
    Task<bool> TryQueueRetryAsync(Guid id, int maxAttempts, bool manual, DateTimeOffset now, CancellationToken cancellationToken);
    Task<ImportJob?> TryClaimNextAsync(string workerId, DateTimeOffset now, DateTimeOffset leaseUntil, int maxAttempts, CancellationToken cancellationToken);
    Task<bool> RenewLeaseAsync(Guid jobId, string workerId, long fencingToken, DateTimeOffset leaseUntil, CancellationToken cancellationToken);
    Task<bool> IsCancellationRequestedAsync(Guid jobId, string workerId, long fencingToken, CancellationToken cancellationToken);
    Task<bool> UpdateProgressAsync(Guid jobId, string workerId, long fencingToken, long processed, long succeeded, long errors, long duplicates, long lastRecord, CancellationToken cancellationToken);
    Task<bool> CompleteAsync(Guid jobId, string workerId, long fencingToken, DateTimeOffset completedAt, CancellationToken cancellationToken);
    Task<bool> FailAsync(
        Guid jobId,
        string workerId,
        long fencingToken,
        string failureCode,
        string reason,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken,
        bool retryable = false,
        DateTimeOffset? nextRetryAt = null);
    Task<IReadOnlyList<Guid>> GetFileRetentionCandidatesAsync(
        DateTimeOffset completedBefore,
        int take,
        CancellationToken cancellationToken);
    Task<IReadOnlyCollection<Guid>> FindExistingJobIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);
    Task<bool> MarkFileDeletedAsync(
        Guid id,
        DateTimeOffset completedBefore,
        DateTimeOffset deletedAt,
        CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
