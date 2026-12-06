using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using YuiImport.Domain.Entities;
using YuiImport.Infrastructure.Persistence;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ErrorExportEndpointTests
{
    private readonly PostgresFixture _postgres;

    public ErrorExportEndpointTests(PostgresFixture postgres)
    {
        _postgres = postgres;
    }

    private async Task<Guid> CreateImportWithErrorsAsync()
    {
        var jobId = Guid.NewGuid();

        var options = new DbContextOptionsBuilder<ImportDbContext>()
            .UseNpgsql(_postgres.ConnectionString)
            .Options;

        await using var db = new ImportDbContext(options);

        db.ImportJobs.Add(ImportJob.CreatePending(
            jobId,
            "errors.csv",
            new string('a', 64),
            null,
            5000,
            DateTimeOffset.UtcNow));

        db.ImportErrors.AddRange(
            ImportError.Create(
                jobId, 2, 3,
                "INVALID_EMAIL", "Email",
                "Invalid, email",
                "C-1", "12345678901", null),

            ImportError.Create(
                jobId, 4, 5,
                "INVALID_PHONE", "Phone",
                "Invalid phone",
                "C-2", "12345678902", null));

        await db.SaveChangesAsync();

        return jobId;
    }

    [Fact]
    public async Task ExportStreamsCsvForExistingImport()
    {
        var jobId = await CreateImportWithErrorsAsync();

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"/api/imports/{jobId}/errors/export");

        Assert.Equal(
            System.Net.HttpStatusCode.OK,
            response.StatusCode);

        Assert.Equal(
            "text/csv",
            response.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();

        Assert.True(
            bytes.Length >= 3 &&
            bytes[0] == 0xEF &&
            bytes[1] == 0xBB &&
            bytes[2] == 0xBF,
            "CSV should contain UTF-8 BOM.");

        var csv = await response.Content.ReadAsStringAsync();

        Assert.Contains("RecordNumber,LineNumber,ErrorCode", csv);
        Assert.Contains("\"Invalid, email\"", csv);
        Assert.Contains("INVALID_EMAIL", csv);
        Assert.Contains("INVALID_PHONE", csv);
    }

    [Fact]
    public async Task ExportFiltersByErrorCode()
    {
        var jobId = await CreateImportWithErrorsAsync();

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var csv = await client.GetStringAsync(
            $"/api/imports/{jobId}/errors/export?errorCode=INVALID_EMAIL");

        Assert.Contains("INVALID_EMAIL", csv);
        Assert.DoesNotContain("INVALID_PHONE", csv);
    }

    [Fact]
    public async Task ExportFiltersByFieldName()
    {
        var jobId = await CreateImportWithErrorsAsync();

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var csv = await client.GetStringAsync(
            $"/api/imports/{jobId}/errors/export?fieldName=Email");

        Assert.Contains("INVALID_EMAIL", csv);
        Assert.DoesNotContain("INVALID_PHONE", csv);
    }

    [Fact]
    public async Task ExportReturnsNotFoundForUnknownImport()
    {
        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            $"/api/imports/{Guid.NewGuid()}/errors/export");

        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            response.StatusCode);
    }

    [Fact]
    public async Task ExportCombinesErrorCodeAndFieldNameFilters()
    {
        var jobId = await CreateImportWithErrorsAsync();

        using var factory = new ApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var csv = await client.GetStringAsync(
            $"/api/imports/{jobId}/errors/export?errorCode=INVALID_EMAIL&fieldName=Email");

        Assert.Contains("INVALID_EMAIL", csv);
        Assert.DoesNotContain("INVALID_PHONE", csv);
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public ApiFactory(string connectionString)
    {
        _connectionString = connectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", _connectionString);
        builder.UseSetting("Import:WorkerEnabled", "false");
        builder.UseSetting("Authentication:SigningKey", "integration-test-signing-key-at-least-32-bytes-long");
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "IntegrationTest";
                options.DefaultChallengeScheme = "IntegrationTest";
                options.DefaultScheme = "IntegrationTest";
            }).AddScheme<AuthenticationSchemeOptions, IntegrationTestAuthHandler>("IntegrationTest", _ => { });
        });
    }
}

public sealed class IntegrationTestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public IntegrationTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "integration-admin"),
            new Claim(ClaimTypes.Name, "integration-admin"),
            new Claim(ClaimTypes.Role, "Admin")
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
