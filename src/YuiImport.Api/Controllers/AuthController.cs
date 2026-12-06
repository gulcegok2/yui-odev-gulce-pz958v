using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using YuiImport.Api.Security;

namespace YuiImport.Api.Controllers;

public sealed record LoginRequest(string Username, string Password);
public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresInSeconds);

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly IReadOnlyList<AuthUserOptions> _users;

    public AuthController(IConfiguration configuration, IOptions<List<AuthUserOptions>> users)
    {
        _configuration = configuration;
        _users = users.Value;
    }

    [AllowAnonymous]
    [HttpPost("token")]
    [EnableRateLimiting("auth")]
    public ActionResult<TokenResponse> Token([FromBody] LoginRequest request)
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";
        var user = _users.FirstOrDefault(candidate =>
            string.Equals(candidate.Username, request.Username, StringComparison.Ordinal));
        if (user is null || user.Username.Length > 128 ||
            user.Role is not ("Admin" or "Importer" or "Reader") ||
            !PasswordHashing.Verify(request.Password, user.PasswordHash))
            return Unauthorized(new ProblemDetails { Status = StatusCodes.Status401Unauthorized, Title = "Invalid username or password." });

        var issuer = _configuration["Authentication:Issuer"] ?? "YuiImport";
        var audience = _configuration["Authentication:Audience"] ?? "YuiImportClients";
        var key = _configuration["Authentication:SigningKey"];
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
            throw new InvalidOperationException("Authentication:SigningKey must contain at least 32 UTF-8 bytes.");

        const int lifetimeSeconds = 900;
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Username),
            new Claim(ClaimTypes.NameIdentifier, user.Username),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role)
        };
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(issuer, audience, claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddSeconds(lifetimeSeconds),
            signingCredentials: credentials);

        return Ok(new TokenResponse(new JwtSecurityTokenHandler().WriteToken(token), "Bearer", lifetimeSeconds));
    }
}

internal static class PasswordHashing
{
    // Format: base64(salt).base64(PBKDF2-SHA256(password, salt, 210000, 32 bytes))
    public static bool Verify(string password, string encoded)
    {
        try
        {
            var parts = encoded.Split('.', 2);
            if (parts.Length != 2) return false;
            var salt = Convert.FromBase64String(parts[0]);
            var expected = Convert.FromBase64String(parts[1]);
            var actual = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
                password, salt, 210_000, System.Security.Cryptography.HashAlgorithmName.SHA256, expected.Length);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}
