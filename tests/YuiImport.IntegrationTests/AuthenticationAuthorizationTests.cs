using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using YuiImport.Api.Controllers;

namespace YuiImport.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class AuthenticationAuthorizationTests
{
    private readonly PostgresFixture _postgres;
    public AuthenticationAuthorizationTests(PostgresFixture postgres) => _postgres = postgres;

    [Fact]
    public async Task JwtIsRequiredAndRolesAreEnforced()
    {
        using var factory = new JwtApiFactory(_postgres.ConnectionString);
        using var client = factory.CreateClient();

        var anonymous = await client.GetAsync("/api/customers");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var tokenResponse = await client.PostAsJsonAsync("/api/auth/token", new LoginRequest("reader-test", "A-long-test-password-123!"));
        Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
        var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotNull(token);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var forbidden = await client.GetAsync("/api/imports");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var allowed = await client.GetAsync("/api/customers");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    private sealed class JwtApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString;
        public JwtApiFactory(string connectionString) => _connectionString = connectionString;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            const string password = "A-long-test-password-123!";
            var salt = Encoding.UTF8.GetBytes("integration-test-salt");
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, 32);
            var encoded = Convert.ToBase64String(salt) + "." + Convert.ToBase64String(hash);

            builder.UseSetting("ConnectionStrings:Postgres", _connectionString);
            builder.UseSetting("Import:WorkerEnabled", "false");
            builder.UseSetting("Authentication:SigningKey", "integration-test-signing-key-at-least-32-bytes-long");
            builder.UseSetting("Authentication:Users:0:Username", "reader-test");
            builder.UseSetting("Authentication:Users:0:PasswordHash", encoded);
            builder.UseSetting("Authentication:Users:0:Role", "Reader");
        }
    }
}
