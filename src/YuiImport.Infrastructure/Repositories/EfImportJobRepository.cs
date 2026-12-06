using Microsoft.EntityFrameworkCore;
using Npgsql;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Domain.Enums;
using YuiImport.Domain.Exceptions;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.Infrastructure.Repositories;

public sealed class EfImportJobRepository : IImportJobRepository
{
    private readonly ImportDbContext _db;

    public EfImportJobRepository(ImportDbContext db)
    {
        _db = db;
    }

    public async Task AddAsync(ImportJob job, CancellationToken cancellationToken)
    {
        _db.ImportJobs.Add(job);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            _db.Entry(job).State = EntityState.Detached;
            throw new IdempotencyConflictException();
        }
    }

    public Task<ImportJob?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        _db.ImportJobs.FirstOrDefaultAsync(job => job.Id == id, cancellationToken);

    public Task<ImportJob?> FindOwnedAsync(Guid id, string ownerId, CancellationToken cancellationToken) =>
        _db.ImportJobs.FirstOrDefaultAsync(job => job.Id == id && job.OwnerId == ownerId, cancellationToken);

    public Task<ImportJob?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        _db.ImportJobs.AsNoTracking().FirstOrDefaultAsync(job => job.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<(IReadOnlyList<ImportJob> Items, int Total)> ListAsync(
        ImportJobStatus? status,
        int skip,
        int take,
        CancellationToken cancellationToken,
        string? ownerId = null)
    {
        var query = _db.ImportJobs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(ownerId))
            query = query.Where(job => job.OwnerId == ownerId);
        if (status is not null)
            query = query.Where(job => job.Status == status);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(job => job.CreatedAt).Skip(skip).Take(take).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<bool> TryQueueRetryAsync(
        Guid id,
        int maxAttempts,
        bool manual,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var query = _db.ImportJobs.Where(job =>
            job.Id == id &&
            job.Status == ImportJobStatus.Failed &&
            job.Retryable &&
            job.AttemptCount < maxAttempts);
        if (!manual)
            query = query.Where(job => job.NextRetryAt != null && job.NextRetryAt <= now);

        var updated = await query.ExecuteUpdateAsync(
            setters => setters
                .SetProperty(job => job.Status, ImportJobStatus.Pending)
                .SetProperty(job => job.NextRetryAt, (DateTimeOffset?)null)
                .SetProperty(job => job.Retryable, false)
                .SetProperty(job => job.FailureCode, (string?)null)
                .SetProperty(job => job.FailureReason, (string?)null)
                .SetProperty(job => job.CompletedAt, (DateTimeOffset?)null)
                .SetProperty(job => job.LockedBy, (string?)null)
                .SetProperty(job => job.LeaseUntil, (DateTimeOffset?)null),
            cancellationToken);
        return updated == 1;
    }


    public async Task<ImportJob?> TryClaimNextAsync(
        string workerId,
        DateTimeOffset now,
        DateTimeOffset leaseUntil,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH exhausted AS (
                UPDATE import_jobs
                SET status = 'Failed',
                    failure_code = 'MAX_ATTEMPTS_EXCEEDED',
                    failure_reason = 'The maximum number of processing attempts was reached.',
                    retryable = false,
                    next_retry_at = NULL,
                    completed_at = {0},
                    lease_until = NULL,
                    locked_by = NULL
                WHERE attempt_count >= {3}
                  AND (
                    (status = 'Processing' AND lease_until IS NOT NULL AND lease_until < {0})
                    OR (status = 'Failed' AND retryable = true)
                  )
                RETURNING id
            ),
            candidate AS (
                SELECT id
                FROM import_jobs
                WHERE (
                    status = 'Pending'
                    OR (status = 'Processing' AND lease_until IS NOT NULL
                        AND lease_until < {0} AND attempt_count < {3})
                    OR (status = 'Failed' AND retryable = true
                        AND next_retry_at IS NOT NULL AND next_retry_at <= {0}
                        AND attempt_count < {3})
                  )
                ORDER BY created_at, id
                LIMIT 1
                FOR UPDATE SKIP LOCKED
            )
            UPDATE import_jobs AS job
            SET status = 'Processing',
                locked_by = {1},
                fencing_token = job.fencing_token + 1,
                lease_until = {2},
                attempt_count = job.attempt_count + 1,
                started_at = COALESCE(job.started_at, {0}),
                completed_at = NULL,
                failure_code = NULL,
                failure_reason = NULL,
                retryable = false,
                next_retry_at = NULL
            FROM candidate
            WHERE job.id = candidate.id
            RETURNING job.*;
            """;

        var claimed = await _db.ImportJobs
            .FromSqlRaw(sql, now, workerId, leaseUntil, Math.Max(1, maxAttempts))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return claimed.FirstOrDefault();
    }

    public async Task<bool> RenewLeaseAsync(
        Guid jobId, string workerId, long fencingToken, DateTimeOffset leaseUntil,
        CancellationToken cancellationToken)
    {
        var affected = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE import_jobs
            SET lease_until = {leaseUntil}
            WHERE id = {jobId} AND status = 'Processing'
              AND locked_by = {workerId} AND fencing_token = {fencingToken}
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<bool> IsCancellationRequestedAsync(
        Guid jobId, string workerId, long fencingToken, CancellationToken cancellationToken)
    {
        return await _db.ImportJobs.AsNoTracking().AnyAsync(job =>
            job.Id == jobId && job.Status == ImportJobStatus.Processing &&
            job.LockedBy == workerId && job.FencingToken == fencingToken && job.CancelRequested,
            cancellationToken);
    }

    public async Task<bool> UpdateProgressAsync(
        Guid jobId, string workerId, long fencingToken, long processed, long succeeded,
        long errors, long duplicates, long lastRecord, CancellationToken cancellationToken)
    {
        var affected = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE import_jobs
            SET processed_records = {processed},
                success_count = {succeeded},
                error_count = {errors},
                duplicate_count = {duplicates},
                last_processed_record = {lastRecord}
            WHERE id = {jobId} AND status = 'Processing'
              AND locked_by = {workerId} AND fencing_token = {fencingToken}
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<bool> CompleteAsync(
        Guid jobId, string workerId, long fencingToken, DateTimeOffset completedAt,
        CancellationToken cancellationToken)
    {
        var affected = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE import_jobs
            SET status = CASE WHEN error_count > 0 OR duplicate_count > 0
                        THEN 'PartiallyCompleted'
                        ELSE 'Completed'
                    END,
            total_records = processed_records,
            completed_at = {completedAt},
            lease_until = NULL,
            locked_by = NULL,
            retryable = false,
            next_retry_at = NULL
            WHERE id = {jobId} AND status = 'Processing'
              AND locked_by = {workerId} AND fencing_token = {fencingToken}
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<bool> FailAsync(
        Guid jobId,
        string workerId,
        long fencingToken,
        string failureCode,
        string reason,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken,
        bool retryable = false,
        DateTimeOffset? nextRetryAt = null)
    {
        // The owner and fencing token guard every state transition. A stale worker
        // cannot overwrite the result produced by a newer attempt.
        var affected = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE import_jobs
            SET status = 'Failed', failure_code = {failureCode}, failure_reason = {reason},
                retryable = {retryable}, next_retry_at = {nextRetryAt}, completed_at = {completedAt},
                lease_until = NULL, locked_by = NULL
            WHERE id = {jobId} AND status = 'Processing'
              AND locked_by = {workerId} AND fencing_token = {fencingToken}
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<IReadOnlyList<Guid>> GetFileRetentionCandidatesAsync(
        DateTimeOffset completedBefore,
        int take,
        CancellationToken cancellationToken)
    {
        take = Math.Max(1, take);

        return await _db.ImportJobs
            .AsNoTracking()
            .Where(job =>
                job.FileDeletedAt == null &&
                job.CompletedAt != null &&
                job.CompletedAt <= completedBefore &&
                (job.Status == ImportJobStatus.Completed ||
                 job.Status == ImportJobStatus.PartiallyCompleted ||
                 (job.Status == ImportJobStatus.Failed && !job.Retryable)))
            .OrderBy(job => job.CompletedAt)
            .ThenBy(job => job.Id)
            .Select(job => job.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<Guid>> FindExistingJobIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return Array.Empty<Guid>();

        return await _db.ImportJobs
            .AsNoTracking()
            .Where(job => ids.Contains(job.Id))
            .Select(job => job.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> MarkFileDeletedAsync(
        Guid id,
        DateTimeOffset completedBefore,
        DateTimeOffset deletedAt,
        CancellationToken cancellationToken)
    {
        var updated = await _db.ImportJobs
            .Where(job =>
                job.Id == id &&
                job.FileDeletedAt == null &&
                job.CompletedAt != null &&
                job.CompletedAt <= completedBefore &&
                (job.Status == ImportJobStatus.Completed ||
                 job.Status == ImportJobStatus.PartiallyCompleted ||
                 (job.Status == ImportJobStatus.Failed && !job.Retryable)))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(job => job.FileDeletedAt, deletedAt),
                cancellationToken);

        return updated == 1;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        _db.SaveChangesAsync(cancellationToken);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres && postgres.SqlState == PostgresErrorCodes.UniqueViolation;
}
