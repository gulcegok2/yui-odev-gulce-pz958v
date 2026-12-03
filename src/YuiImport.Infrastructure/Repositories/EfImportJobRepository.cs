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

    public Task<ImportJob?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        _db.ImportJobs.AsNoTracking().FirstOrDefaultAsync(job => job.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<(IReadOnlyList<ImportJob> Items, int Total)> ListAsync(
        ImportJobStatus? status,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.ImportJobs.AsNoTracking();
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
                .SetProperty(job => job.LockedBy, (string?)null)
                .SetProperty(job => job.LeaseUntil, (DateTimeOffset?)null),
            cancellationToken);
        return updated == 1;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        _db.SaveChangesAsync(cancellationToken);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres && postgres.SqlState == PostgresErrorCodes.UniqueViolation;
}
