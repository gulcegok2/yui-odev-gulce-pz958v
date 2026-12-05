using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using YuiImport.Application.DTOs;
using YuiImport.Domain.Entities;
using YuiImport.Domain.Enums;
using YuiImport.Infrastructure.Repositories;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class CustomerAndReportEndpointTests
{
    private readonly PostgresFixture _postgres;

    public CustomerAndReportEndpointTests(PostgresFixture postgres)
    {
        _postgres = postgres;
    }

    [Fact]
    public async Task CustomersListSupportsFiltersAndPagination()
    {
        var jobId = Guid.NewGuid();
        var options = CreateDbOptions();
        var importedAt = DateTimeOffset.UtcNow;

        await using (var db = new ImportDbContext(options))
        {
            db.ImportJobs.Add(CreateJob(jobId, importedAt));
            db.Customers.AddRange(
                CreateCustomer(jobId, "CUST-A", "11111111111", 2, importedAt),
                CreateCustomer(jobId, "CUST-B", "22222222222", 3, importedAt));
            await db.SaveChangesAsync();
        }

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<PageDto<CustomerDto>>(
            $"/api/customers?importJobId={jobId}&page=2&pageSize=1");

        Assert.NotNull(page);
        Assert.Equal(2, page.Total);
        Assert.Equal(2, page.Page);
        Assert.Equal(1, page.PageSize);
        Assert.Equal("CUST-B", Assert.Single(page.Items).CustomerId);

        var byCustomerId = await client.GetFromJsonAsync<PageDto<CustomerDto>>(
            $"/api/customers?customerId=CUST-A");

        Assert.NotNull(byCustomerId);
        Assert.Equal(1, byCustomerId.Total);
        Assert.Equal("11111111111", Assert.Single(byCustomerId.Items).NationalId);

        var byNationalId = await client.GetFromJsonAsync<PageDto<CustomerDto>>(
            "/api/customers?nationalId=22222222222");

        Assert.NotNull(byNationalId);
        Assert.Equal("CUST-B", Assert.Single(byNationalId.Items).CustomerId);
    }

    [Fact]
    public async Task CustomerDetailReturnsCustomerAndUnknownIdReturnsNotFound()
    {
        var jobId = Guid.NewGuid();
        var options = CreateDbOptions();
        var importedAt = DateTimeOffset.UtcNow;
        long customerDatabaseId;

        await using (var db = new ImportDbContext(options))
        {
            db.ImportJobs.Add(CreateJob(jobId, importedAt));
            var customer = CreateCustomer(jobId, "DETAIL-1", "33333333333", 2, importedAt);
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            customerDatabaseId = customer.Id;
        }

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var customerResponse = await client.GetAsync($"/api/customers/{customerDatabaseId}");
        Assert.Equal(HttpStatusCode.OK, customerResponse.StatusCode);
        var customerDto = await customerResponse.Content.ReadFromJsonAsync<CustomerDto>();
        Assert.NotNull(customerDto);
        Assert.Equal("DETAIL-1", customerDto.CustomerId);

        var missingResponse = await client.GetAsync("/api/customers/9223372036854775000");
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
    }

    [Fact]
    public async Task ReportSummaryCanBeRestrictedToCreatedAtRange()
    {
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        var jobId = Guid.NewGuid();

        await using (var db = new ImportDbContext(CreateDbOptions()))
        {
            db.ImportJobs.Add(CreateJob(jobId, createdAt));
            await db.SaveChangesAsync();
        }

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var from = createdAt.AddMinutes(-1).ToString("O");
        var to = createdAt.AddMinutes(1).ToString("O");
        var report = await client.GetFromJsonAsync<ImportReportDto>(
            $"/api/reports/summary?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");

        Assert.NotNull(report);
        Assert.Equal(1, report.JobCount);
        Assert.Equal(1, report.Pending);
        Assert.Equal(0, report.SuccessCount);
        Assert.Equal(0, report.ErrorCount);
        Assert.Equal(0, report.DuplicateCount);
    }


    [Fact]
    public async Task ImportProgressTracksDuplicatesSeparatelyAndCompletesPartially()
    {
        var jobId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await using (var db = new ImportDbContext(CreateDbOptions()))
        {
            db.ImportJobs.Add(CreateJob(jobId, now));
            await db.SaveChangesAsync();

            const string workerId = "duplicate-count-test-worker";
            const long fencingToken = 1;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE import_jobs
                SET status = 'Processing', locked_by = {workerId}, fencing_token = {fencingToken},
                    lease_until = {now.AddMinutes(2)}
                WHERE id = {jobId}
                """, CancellationToken.None);

            var repository = new EfImportJobRepository(db);
            var updated = await repository.UpdateProgressAsync(
                jobId, workerId, fencingToken,
                processed: 5, succeeded: 2, errors: 1, duplicates: 2, lastRecord: 5,
                cancellationToken: CancellationToken.None);
            Assert.True(updated);

            var completed = await repository.CompleteAsync(
                jobId, workerId, fencingToken,
                DateTimeOffset.UtcNow, CancellationToken.None);
            Assert.True(completed);

            db.ChangeTracker.Clear();
            var persisted = await db.ImportJobs.AsNoTracking().SingleAsync(job => job.Id == jobId);
            Assert.Equal(5, persisted.ProcessedRecords);
            Assert.Equal(5, persisted.TotalRecords);
            Assert.Equal(2, persisted.SuccessCount);
            Assert.Equal(1, persisted.ErrorCount);
            Assert.Equal(2, persisted.DuplicateCount);
            Assert.Equal(ImportJobStatus.PartiallyCompleted, persisted.Status);
        }

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();
        var jobDto = await client.GetFromJsonAsync<ImportJobDto>($"/api/imports/{jobId}");
        Assert.NotNull(jobDto);
        Assert.Equal(2, jobDto.DuplicateCount);

        var progress = await client.GetFromJsonAsync<ImportProgressDto>($"/api/imports/{jobId}/progress");
        Assert.NotNull(progress);
        Assert.Equal(2, progress.DuplicateCount);
        Assert.Equal(5, progress.TotalRecords);

        var report = await client.GetFromJsonAsync<ImportReportDto>("/api/reports/summary");
        Assert.NotNull(report);
        Assert.True(report.DuplicateCount >= 2);
    }

    [Fact]
    public async Task ImportsReportEndpointReturnsReport()
    {
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-20);
        var jobId = Guid.NewGuid();

        await using (var db = new ImportDbContext(CreateDbOptions()))
        {
            db.ImportJobs.Add(CreateJob(jobId, createdAt));
            await db.SaveChangesAsync();
        }

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var from = Uri.EscapeDataString(createdAt.AddMinutes(-1).ToString("O"));
        var to = Uri.EscapeDataString(createdAt.AddMinutes(1).ToString("O"));
        var report = await client.GetFromJsonAsync<ImportReportDto>(
            $"/api/reports/imports?from={from}&to={to}");

        Assert.NotNull(report);
        Assert.Equal(1, report.JobCount);
        Assert.Equal(1, report.Pending);
    }

    private DbContextOptions<ImportDbContext> CreateDbOptions() =>
        new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(_postgres.ConnectionString)
            .Options;

    private static ImportJob CreateJob(Guid jobId, DateTimeOffset createdAt) =>
        ImportJob.CreatePending(
            jobId,
            "reporting-test.csv",
            Guid.NewGuid().ToString("N").PadRight(64, '0'),
            null,
            5000,
            createdAt);

    private static Customer CreateCustomer(
        Guid jobId,
        string customerId,
        string nationalId,
        int sourceRecordNumber,
        DateTimeOffset importedAt) =>
        Customer.Accept(
            customerId,
            "Test",
            "Customer",
            nationalId,
            $"{customerId.ToLowerInvariant()}@example.com",
            "05321234567",
            new DateOnly(1990, 1, 2),
            importedAt,
            jobId,
            sourceRecordNumber,
            importedAt);
}
