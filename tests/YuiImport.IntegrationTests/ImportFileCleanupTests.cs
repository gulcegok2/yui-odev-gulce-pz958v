using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using YuiImport.Application.Common;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.BackgroundJobs;
using YuiImport.Infrastructure.Persistence;
using YuiImport.Infrastructure.Repositories;
using YuiImport.Infrastructure.Storage;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ImportFileCleanupTests : IAsyncLifetime
{
    private readonly PostgresFixture _postgres;
    private readonly string _storagePath = Path.Combine(
        Path.GetTempPath(),
        "yui-import-cleanup-tests",
        Guid.NewGuid().ToString("N"));

    public ImportFileCleanupTests(PostgresFixture postgres)
    {
        _postgres = postgres;
    }

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_storagePath);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CleanupDeletesExpiredTerminalFilesButPreservesRetryableAndRecentJobs()
    {
        var now = DateTimeOffset.UtcNow;
        var options = CreateDbOptions();
        await ResetDatabaseAsync(options);

        var expiredCompletedId = Guid.NewGuid();
        var retryableFailedId = Guid.NewGuid();
        var permanentFailedId = Guid.NewGuid();
        var recentCompletedId = Guid.NewGuid();

        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(CreateJob(expiredCompletedId, now.AddDays(-30)));
            setup.ImportJobs.Add(CreateJob(retryableFailedId, now.AddDays(-20)));
            setup.ImportJobs.Add(CreateJob(permanentFailedId, now.AddDays(-15)));
            setup.ImportJobs.Add(CreateJob(recentCompletedId, now.AddDays(-1)));
            await setup.SaveChangesAsync();
        }

        var importOptions = CreateImportOptions();
        var fileStore = new LocalImportFileStore(Options.Create(importOptions));
        CreateFinalFile(expiredCompletedId);
        CreateFinalFile(retryableFailedId);
        CreateFinalFile(permanentFailedId);
        CreateFinalFile(recentCompletedId);

        await using (var db = new ImportDbContext(options))
        {
            var repository = new EfImportJobRepository(db);

            var expiredClaim = await repository.TryClaimNextAsync(
                "cleanup-test-worker", now.AddDays(-20), now.AddDays(-19), 3, CancellationToken.None);
            Assert.NotNull(expiredClaim);
            Assert.Equal(expiredCompletedId, expiredClaim!.Id);
            Assert.True(await repository.CompleteAsync(
                expiredCompletedId, "cleanup-test-worker", expiredClaim.FencingToken,
                now.AddDays(-10), CancellationToken.None));

            var retryableClaim = await repository.TryClaimNextAsync(
                "cleanup-test-worker", now.AddDays(-10), now.AddDays(-9), 3, CancellationToken.None);
            Assert.NotNull(retryableClaim);
            Assert.Equal(retryableFailedId, retryableClaim!.Id);
            Assert.True(await repository.FailAsync(
                retryableFailedId, "cleanup-test-worker", retryableClaim.FencingToken,
                ImportJob.TransientDatabase, "Temporary database failure.",
                now.AddDays(-9), CancellationToken.None,
                retryable: true, nextRetryAt: now.AddDays(1)));

            var permanentClaim = await repository.TryClaimNextAsync(
                "cleanup-test-worker", now.AddDays(-8), now.AddDays(-7), 3, CancellationToken.None);
            Assert.NotNull(permanentClaim);
            Assert.Equal(permanentFailedId, permanentClaim!.Id);
            Assert.True(await repository.FailAsync(
                permanentFailedId, "cleanup-test-worker", permanentClaim.FencingToken,
                "CSV_UNRECOVERABLE", "The CSV cannot be resumed.",
                now.AddDays(-8), CancellationToken.None));

            var recentClaim = await repository.TryClaimNextAsync(
                "cleanup-test-worker", now.AddHours(-2), now.AddHours(-1), 3, CancellationToken.None);
            Assert.NotNull(recentClaim);
            Assert.Equal(recentCompletedId, recentClaim!.Id);
            Assert.True(await repository.CompleteAsync(
                recentCompletedId, "cleanup-test-worker", recentClaim.FencingToken,
                now.AddHours(-1), CancellationToken.None));
        }

        await using (var cleanupDb = new ImportDbContext(options))
        {
            var cleanup = CreateCleanupService(importOptions, cleanupDb, fileStore);
            await cleanup.CleanupOnceAsync(now, CancellationToken.None);
            await cleanup.CleanupOnceAsync(now, CancellationToken.None);
        }

        Assert.False(File.Exists(FinalPath(expiredCompletedId)));
        Assert.False(File.Exists(FinalPath(permanentFailedId)));
        Assert.True(File.Exists(FinalPath(retryableFailedId)));
        Assert.True(File.Exists(FinalPath(recentCompletedId)));

        await using var verify = new ImportDbContext(options);
        var expired = await verify.ImportJobs.SingleAsync(job => job.Id == expiredCompletedId);
        var retryable = await verify.ImportJobs.SingleAsync(job => job.Id == retryableFailedId);
        var permanent = await verify.ImportJobs.SingleAsync(job => job.Id == permanentFailedId);
        var recent = await verify.ImportJobs.SingleAsync(job => job.Id == recentCompletedId);

        Assert.NotNull(expired.FileDeletedAt);
        Assert.NotNull(permanent.FileDeletedAt);
        Assert.Null(retryable.FileDeletedAt);
        Assert.True(retryable.Retryable);
        Assert.Null(recent.FileDeletedAt);
    }

    [Fact]
    public async Task CleanupRemovesStalePartialAndOrphanFilesButKeepsRecentAndTrackedFiles()
    {
        var now = DateTimeOffset.UtcNow;
        var options = CreateDbOptions();
        await ResetDatabaseAsync(options);

        var trackedJobId = Guid.NewGuid();
        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(CreateJob(trackedJobId, now.AddDays(-2)));
            await setup.SaveChangesAsync();
        }

        var stalePartialId = Guid.NewGuid();
        var recentPartialId = Guid.NewGuid();
        var oldOrphanId = Guid.NewGuid();
        var recentOrphanId = Guid.NewGuid();

        var stalePartial = PartialPath(stalePartialId);
        var recentPartial = PartialPath(recentPartialId);
        var oldOrphan = FinalPath(oldOrphanId);
        var recentOrphan = FinalPath(recentOrphanId);
        var trackedFile = FinalPath(trackedJobId);

        foreach (var path in new[] { stalePartial, recentPartial, oldOrphan, recentOrphan, trackedFile })
            File.WriteAllText(path, "test");

        SetLastWrite(stalePartial, now.AddHours(-48));
        SetLastWrite(recentPartial, now.AddHours(-2));
        SetLastWrite(oldOrphan, now.AddHours(-3));
        SetLastWrite(recentOrphan, now.AddMinutes(-20));
        SetLastWrite(trackedFile, now.AddHours(-3));

        var importOptions = CreateImportOptions();
        var fileStore = new LocalImportFileStore(Options.Create(importOptions));
        await using (var cleanupDb = new ImportDbContext(options))
        {
            var cleanup = CreateCleanupService(importOptions, cleanupDb, fileStore);
            await cleanup.CleanupOnceAsync(now, CancellationToken.None);
        }

        Assert.False(File.Exists(stalePartial));
        Assert.True(File.Exists(recentPartial));
        Assert.False(File.Exists(oldOrphan));
        Assert.True(File.Exists(recentOrphan));
        Assert.True(File.Exists(trackedFile));
    }

    private DbContextOptions<ImportDbContext> CreateDbOptions() =>
        new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(_postgres.ConnectionString)
            .Options;

    private async Task ResetDatabaseAsync(DbContextOptions<ImportDbContext> options)
    {
        await using var db = new ImportDbContext(options);
        await db.ImportErrors.ExecuteDeleteAsync();
        await db.Customers.ExecuteDeleteAsync();
        await db.ImportJobs.ExecuteDeleteAsync();
    }

    private ImportOptions CreateImportOptions() =>
        new()
        {
            StoragePath = _storagePath,
            FileRetentionDays = 7,
            PartialFileMaxAgeHours = 24,
            OrphanFinalFileMaxAgeHours = 1,
            FileCleanupBatchSize = 100
        };

    private static ImportFileCleanupService CreateCleanupService(
        ImportOptions options,
        ImportDbContext db,
        IImportFileStore fileStore)
    {
        return new ImportFileCleanupService(
            new EfImportJobRepository(db),
            fileStore,
            Options.Create(options),
            NullLogger<ImportFileCleanupService>.Instance);
    }

    private static ImportJob CreateJob(Guid id, DateTimeOffset createdAt) =>
        ImportJob.CreatePending(
            id,
            "cleanup.csv",
            new string('a', 64),
            null,
            5000,
            createdAt);

    private void CreateFinalFile(Guid jobId) =>
        File.WriteAllText(FinalPath(jobId), "test");

    private string FinalPath(Guid jobId) =>
        Path.Combine(_storagePath, $"{jobId:N}.csv");

    private string PartialPath(Guid jobId) =>
        Path.Combine(_storagePath, $"{jobId:N}.csv.partial");

    private static void SetLastWrite(string path, DateTimeOffset value) =>
        File.SetLastWriteTimeUtc(path, value.UtcDateTime);
}
