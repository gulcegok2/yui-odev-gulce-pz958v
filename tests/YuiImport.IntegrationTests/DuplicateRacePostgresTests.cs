using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using YuiImport.Application.Imports;
using YuiImport.Application.Interfaces;
using YuiImport.Domain.Entities;
using YuiImport.Domain.Imports;
using YuiImport.Infrastructure.Persistence;
using YuiImport.Infrastructure.Services;
using Xunit.Abstractions;

namespace YuiImport.IntegrationTests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        var options = new DbContextOptionsBuilder<ImportDbContext>().UseNpgsql(ConnectionString).Options;
        await using var db = new ImportDbContext(options);
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition(PostgresCollection.Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}

[Collection(PostgresCollection.Name)]
public sealed class DuplicateRacePostgresTests
{
    private readonly PostgresFixture _postgres;
    private readonly ITestOutputHelper _output;

    public DuplicateRacePostgresTests(
        PostgresFixture postgres,
        ITestOutputHelper output)
    {
        _postgres = postgres;
        _output = output;
    }

    [Fact]
    public async Task StaleNationalIdConflictDoesNotDropTheSiblingCustomerId()
    {
        await ClearCustomersAsync(Options());
        var job1 = Guid.NewGuid();
        var job2 = Guid.NewGuid();
        var options = Options();
        await using (var db = new ImportDbContext(options))
        {
            db.ImportJobs.Add(Job(job1, "a"));
            db.ImportJobs.Add(Job(job2, "b"));
            await db.SaveChangesAsync();
        }

        await using var session = await PostgresDuplicateBatchSession.BeginAsync(_postgres.ConnectionString, CancellationToken.None);
        var store = new CommitCompetitorAfterFirstRead(session, options, job2);
        var result = await DuplicateBatchCoordinator.ExecuteAsync(
            job1,
            new[] { Candidate(10, "A", "X"), Candidate(20, "B", "X") },
            store,
            DateTimeOffset.UtcNow,
            CancellationToken.None);
        await session.CommitAsync(CancellationToken.None);

        Assert.Equal(20, Assert.Single(result.ConfirmedWinners).RecordNumber);
        var rejected = Assert.Single(result.Rejected);
        Assert.Equal(10, rejected.RecordNumber);
        Assert.Equal(DuplicateBatchPlanner.DuplicateInDatabase, rejected.PrimaryErrorCode);

        await using var verify = new ImportDbContext(options);
        var customers = await verify.Customers.ToListAsync();
        Assert.Contains(customers, customer => customer.ImportJobId == job2 && customer.NationalId == "A" && customer.CustomerId == "Q");
        Assert.Contains(customers, customer => customer.ImportJobId == job1 && customer.NationalId == "B" && customer.CustomerId == "X");
        Assert.DoesNotContain(customers, customer => customer.NationalId == "A" && customer.CustomerId == "X");
    }

    private static async Task ClearCustomersAsync(
    DbContextOptions<ImportDbContext> options)
{
    await using var db = new ImportDbContext(options);
    await db.Customers.ExecuteDeleteAsync();
}

    [Fact]
    public async Task EqualTextInNationalIdAndCustomerIdCanBothBeStored()
    {
        var jobId = Guid.NewGuid();
        var options = Options();
        await ClearCustomersAsync(options);
        await using (var db = new ImportDbContext(options))
        {
            db.ImportJobs.Add(Job(jobId, "c"));
            await db.SaveChangesAsync();
        }

        await using var session = await PostgresDuplicateBatchSession.BeginAsync(_postgres.ConnectionString, CancellationToken.None);
        var result = await DuplicateBatchCoordinator.ExecuteAsync(
            jobId,
            new[] { Candidate(10, "X", "1"), Candidate(20, "1", "X") },
            session,
            DateTimeOffset.UtcNow,
            CancellationToken.None);
        await session.CommitAsync(CancellationToken.None);

        Assert.Equal(2, result.ConfirmedWinners.Count);
        Assert.Empty(result.Rejected);
    }

    private DbContextOptions<ImportDbContext> Options() =>
        new DbContextOptionsBuilder<ImportDbContext>().UseNpgsql(_postgres.ConnectionString).Options;

    private static ImportJob Job(Guid id, string hashSeed) =>
        ImportJob.CreatePending(id, $"{hashSeed}.csv", hashSeed.PadRight(64, '0'), null, 5000, DateTimeOffset.UtcNow);

    private static ImportCandidate Candidate(int recordNumber, string nationalId, string customerId) =>
        new(recordNumber, customerId, "Ada", "Lovelace", nationalId, "ada@example.com", "05321234567",
            new DateOnly(1990, 1, 2), DateTimeOffset.Parse("2024-01-01T00:00:00Z"));

    private sealed class CommitCompetitorAfterFirstRead : IDuplicateBatchStore
    {
        private readonly PostgresDuplicateBatchSession _inner;
        private readonly DbContextOptions<ImportDbContext> _options;
        private readonly Guid _otherJobId;
        private int _reads;

        public CommitCompetitorAfterFirstRead(
            PostgresDuplicateBatchSession inner,
            DbContextOptions<ImportDbContext> options,
            Guid otherJobId)
        {
            _inner = inner;
            _options = options;
            _otherJobId = otherJobId;
        }

        public async Task<Occupancy> ReadOccupiedAsync(
            IReadOnlyCollection<string> nationalIds,
            IReadOnlyCollection<string> customerIds,
            CancellationToken cancellationToken)
        {
            var occupancy = await _inner.ReadOccupiedAsync(nationalIds, customerIds, cancellationToken);
            if (++_reads == 1)
            {
                await using var db = new ImportDbContext(_options);
                db.Customers.Add(Customer.Accept(
                    "Q", "Grace", "Hopper", "A", "grace@example.com", "05320000000",
                    new DateOnly(1906, 12, 9), DateTimeOffset.Parse("2024-01-01T00:00:00Z"),
                    _otherJobId, 2, DateTimeOffset.UtcNow));
                await db.SaveChangesAsync(cancellationToken);
            }

            return occupancy;
        }

        public Task<IReadOnlyCollection<int>> InsertWinnersAsync(
            Guid importJobId,
            IReadOnlyList<ImportCandidate> winners,
            DateTimeOffset importedAt,
            CancellationToken cancellationToken) =>
            _inner.InsertWinnersAsync(importJobId, winners, importedAt, cancellationToken);
    }
}
