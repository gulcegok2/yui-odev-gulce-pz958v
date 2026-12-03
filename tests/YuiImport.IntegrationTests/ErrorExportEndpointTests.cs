using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace YuiImport.IntegrationTests;

public sealed class ErrorExportEndpointTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public ErrorExportEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ExportReturnsNotImplemented()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync($"/api/imports/{Guid.NewGuid()}/errors/export");

        Assert.Equal(System.Net.HttpStatusCode.NotImplemented, response.StatusCode);
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", "Host=127.0.0.1;Port=1;Database=yui_import;Username=yui;Password=unused");
    }
}
