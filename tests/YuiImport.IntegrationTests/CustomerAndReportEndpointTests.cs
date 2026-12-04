using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using YuiImport.Application.DTOs;
using YuiImport.Domain.Entities;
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
