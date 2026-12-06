using Microsoft.EntityFrameworkCore;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;
using YuiImport.Infrastructure.Repositories;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ImportJobOwnershipTests
{
    private readonly PostgresFixture _postgres;
    public ImportJobOwnershipTests(PostgresFixture postgres) => _postgres = postgres;

    [Fact]
    public async Task FindOwnedReturnsOnlyTheAuthenticatedOwnersJob()
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var options = new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(_postgres.ConnectionString).Options;
        await using (var db = new ImportDbContext(options))
        {
            db.ImportJobs.Add(ImportJob.CreatePending(id, "owner-test.csv", new string('a', 64), null, 5000, now, "alice"));
            await db.SaveChangesAsync();
        }

        await using var queryDb = new ImportDbContext(options);
        var repository = new EfImportJobRepository(queryDb);
        Assert.NotNull(await repository.FindOwnedAsync(id, "alice", CancellationToken.None));
        Assert.Null(await repository.FindOwnedAsync(id, "bob", CancellationToken.None));
    }
}
