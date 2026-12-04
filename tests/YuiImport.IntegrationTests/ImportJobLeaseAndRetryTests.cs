using Microsoft.EntityFrameworkCore;
using YuiImport.Domain.Entities;
using YuiImport.Domain.Enums;
using YuiImport.Infrastructure.Persistence;
using YuiImport.Infrastructure.Repositories;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ImportJobLeaseAndRetryTests
{
    private readonly PostgresFixture _postgres;

    public ImportJobLeaseAndRetryTests(PostgresFixture postgres)
    {
        _postgres = postgres;
    }

    [Fact]
    public async Task TransientFailurePersistsRetrySchedule()
    {
        var jobId = Guid.NewGuid();
        var options = CreateOptions();
        var now = DateTimeOffset.UtcNow;
        await ResetDatabaseAsync(options);

        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(CreateJob(jobId));
            await setup.SaveChangesAsync();
        }

        await using (var db = new ImportDbContext(options))
        {
            var repository = new EfImportJobRepository(db);
            var claimed = await repository.TryClaimNextAsync(
                "retry-test-worker", now, now.AddMinutes(2), 3, CancellationToken.None);

            Assert.NotNull(claimed);
            var retryAt = now.AddMinutes(1);

            var updated = await repository.FailAsync(
                jobId,
                "retry-test-worker",
                claimed!.FencingToken,
                ImportJob.TransientDatabase,
                "Database connection was interrupted.",
                now,
                CancellationToken.None,
                retryable: true,
                nextRetryAt: retryAt);

            Assert.True(updated);
        }

        await using (var verify = new ImportDbContext(options))
        {
            var failed = await verify.ImportJobs.SingleAsync(job => job.Id == jobId);
            Assert.Equal(ImportJobStatus.Failed, failed.Status);
            Assert.True(failed.Retryable);
            Assert.NotNull(failed.NextRetryAt);
            Assert.InRange(
                (failed.NextRetryAt!.Value - now.AddMinutes(1)).Duration(),
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(1));
            Assert.Equal(1, failed.AttemptCount);
        }

        await using (var db = new ImportDbContext(options))
        {
            var repository = new EfImportJobRepository(db);
            var tooEarly = await repository.TryClaimNextAsync(
                "early-retry-worker",
                now.AddSeconds(59),
                now.AddMinutes(3),
                3,
                CancellationToken.None);
            Assert.Null(tooEarly);

            var retried = await repository.TryClaimNextAsync(
                "scheduled-retry-worker",
                now.AddMinutes(1),
                now.AddMinutes(3),
                3,
                CancellationToken.None);

            Assert.NotNull(retried);
            Assert.Equal(2, retried!.AttemptCount);
            Assert.Equal(ImportJobStatus.Processing, retried.Status);
            Assert.False(retried.Retryable);
            Assert.Null(retried.NextRetryAt);
            Assert.Null(retried.FailureCode);
        }
    }

    [Fact]
    public async Task ExpiredLeaseCanBeReclaimedAndOldFencingTokenCannotWrite()
    {
        var jobId = Guid.NewGuid();
        var options = CreateOptions();
        var now = DateTimeOffset.UtcNow;
        await ResetDatabaseAsync(options);

        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(CreateJob(jobId));
            await setup.SaveChangesAsync();
        }

        await using var db = new ImportDbContext(options);
        var repository = new EfImportJobRepository(db);

        var firstClaim = await repository.TryClaimNextAsync(
            "worker-one", now, now.AddSeconds(5), 3, CancellationToken.None);
        Assert.NotNull(firstClaim);

        var secondClaim = await repository.TryClaimNextAsync(
            "worker-two", now.AddSeconds(6), now.AddMinutes(2), 3, CancellationToken.None);
        Assert.NotNull(secondClaim);
        Assert.True(secondClaim!.FencingToken > firstClaim!.FencingToken);

        var staleRenewal = await repository.RenewLeaseAsync(
            jobId, "worker-one", firstClaim.FencingToken,
            now.AddMinutes(3), CancellationToken.None);
        Assert.False(staleRenewal);

        var staleFailure = await repository.FailAsync(
            jobId, "worker-one", firstClaim.FencingToken,
            "STALE_FAILURE", "A stale worker must not overwrite the job.",
            now.AddMinutes(1), CancellationToken.None);
        Assert.False(staleFailure);

        var currentRenewal = await repository.RenewLeaseAsync(
            jobId, "worker-two", secondClaim.FencingToken,
            now.AddMinutes(3), CancellationToken.None);
        Assert.True(currentRenewal);
    }

    [Fact]
    public async Task ExpiredLeaseAtAttemptLimitBecomesPermanentFailure()
    {
        var jobId = Guid.NewGuid();
        var options = CreateOptions();
        var now = DateTimeOffset.UtcNow;
        await ResetDatabaseAsync(options);

        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(CreateJob(jobId));
            await setup.SaveChangesAsync();
        }

        await using (var db = new ImportDbContext(options))
        {
            var repository = new EfImportJobRepository(db);
            var firstClaim = await repository.TryClaimNextAsync(
                "last-attempt-worker", now, now.AddSeconds(5), 1, CancellationToken.None);
            Assert.NotNull(firstClaim);

            var nextClaim = await repository.TryClaimNextAsync(
                "replacement-worker", now.AddSeconds(6), now.AddMinutes(2), 1, CancellationToken.None);
            Assert.Null(nextClaim);
        }

        await using (var verify = new ImportDbContext(options))
        {
            var failed = await verify.ImportJobs.SingleAsync(job => job.Id == jobId);
            Assert.Equal(ImportJobStatus.Failed, failed.Status);
            Assert.Equal("MAX_ATTEMPTS_EXCEEDED", failed.FailureCode);
            Assert.False(failed.Retryable);
            Assert.Null(failed.LeaseUntil);
            Assert.Null(failed.LockedBy);
        }
    }

    [Fact]
    public async Task CancellationRequestIsVisibleOnlyToCurrentLeaseOwner()
    {
        var jobId = Guid.NewGuid();
        var options = CreateOptions();
        var now = DateTimeOffset.UtcNow;
        await ResetDatabaseAsync(options);

        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(CreateJob(jobId));
            await setup.SaveChangesAsync();
        }

        long fencingToken;
        await using (var db = new ImportDbContext(options))
        {
            var repository = new EfImportJobRepository(db);
            var claimed = await repository.TryClaimNextAsync(
                "cancel-test-worker", now, now.AddMinutes(2), 3, CancellationToken.None);
            Assert.NotNull(claimed);
            fencingToken = claimed!.FencingToken;
        }

        await using (var db = new ImportDbContext(options))
        {
            var job = await db.ImportJobs.SingleAsync(item => item.Id == jobId);
            job.RequestCancel();
            await db.SaveChangesAsync();
        }

        await using (var db = new ImportDbContext(options))
        {
            var repository = new EfImportJobRepository(db);
            Assert.True(await repository.IsCancellationRequestedAsync(
                jobId, "cancel-test-worker", fencingToken, CancellationToken.None));
            Assert.False(await repository.IsCancellationRequestedAsync(
                jobId, "another-worker", fencingToken, CancellationToken.None));
        }
    }

    private static async Task ResetDatabaseAsync(DbContextOptions<ImportDbContext> options)
    {
        await using var db = new ImportDbContext(options);
        await db.ImportErrors.ExecuteDeleteAsync();
        await db.Customers.ExecuteDeleteAsync();
        await db.ImportJobs.ExecuteDeleteAsync();
    }

    private DbContextOptions<ImportDbContext> CreateOptions() =>
        new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(_postgres.ConnectionString)
            .Options;

    private static ImportJob CreateJob(Guid id) =>
        ImportJob.CreatePending(
            id,
            "lease-retry.csv",
            new string('a', 64),
            null,
            5000,
            DateTimeOffset.UtcNow);
}
