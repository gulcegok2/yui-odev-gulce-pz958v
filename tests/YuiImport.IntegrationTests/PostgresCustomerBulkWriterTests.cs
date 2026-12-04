using Microsoft.EntityFrameworkCore;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;
using YuiImport.Infrastructure.Repositories;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class PostgresCustomerBulkWriterTests
{
    private readonly PostgresFixture _postgres;

    public PostgresCustomerBulkWriterTests(PostgresFixture postgres)
    {
        _postgres = postgres;
    }

    [Fact]
    public async Task BinaryCopyInsertsBatchAndReportsUniqueKeyConflicts()
    {
        var options = new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(_postgres.ConnectionString)
            .Options;

        await using (var cleanup = new ImportDbContext(options))
        {
            await cleanup.Customers.ExecuteDeleteAsync();
            await cleanup.ImportErrors.ExecuteDeleteAsync();
            await cleanup.ImportJobs.ExecuteDeleteAsync();
        }

        var existingJobId = Guid.NewGuid();
        var importJobId = Guid.NewGuid();
        await using (var setup = new ImportDbContext(options))
        {
            setup.ImportJobs.Add(Job(existingJobId, "existing"));
            setup.ImportJobs.Add(Job(importJobId, "incoming"));
            setup.Customers.Add(Customer.Accept(
                "already-used", "Existing", "Customer", "11111111111",
                "existing@example.com", "05320000000",
                new DateOnly(1990, 1, 1), DateTimeOffset.Parse("2024-01-01T00:00:00Z"),
                existingJobId, 2, DateTimeOffset.UtcNow));
            await setup.SaveChangesAsync();
        }

        await using (var db = new ImportDbContext(options))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var writer = new PostgresCustomerBulkWriter(db);
            var skipped = await writer.InsertAsync(
                new[]
                {
                    Customer.Accept(
                        "already-used", "Duplicate", "Customer", "22222222222",
                        "duplicate@example.com", "05320000001",
                        new DateOnly(1991, 1, 1), DateTimeOffset.Parse("2024-01-01T00:00:00Z"),
                        importJobId, 2, DateTimeOffset.UtcNow),
                    Customer.Accept(
                        "new-customer", "New", "Customer", "33333333333",
                        "new@example.com", "05320000002",
                        new DateOnly(1992, 1, 1), DateTimeOffset.Parse("2024-01-01T00:00:00Z"),
                        importJobId, 3, DateTimeOffset.UtcNow)
                },
                CancellationToken.None);

            Assert.Equal(new[] { 2 }, skipped);
            await transaction.CommitAsync();
        }

        await using var verify = new ImportDbContext(options);
        Assert.Equal(2, await verify.Customers.CountAsync());
        Assert.Contains(await verify.Customers.ToListAsync(),
            customer => customer.CustomerId == "new-customer" && customer.ImportJobId == importJobId);
    }

    private static ImportJob Job(Guid id, string seed) =>
        ImportJob.CreatePending(id, $"{seed}.csv", seed.PadRight(64, '0'), null, 5000, DateTimeOffset.UtcNow);
}
